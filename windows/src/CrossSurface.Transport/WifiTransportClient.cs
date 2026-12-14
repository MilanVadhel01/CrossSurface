using System.Buffers.Binary;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using CrossSurface.Core.Layout;
using CrossSurface.Core.Protocol;

namespace CrossSurface.Transport;

/// <summary>
/// Connects to the Android CrossSurface agent over local Wi-Fi using HMAC-SHA256
/// pairing authentication and AES-256-GCM per-frame encryption.
/// </summary>
public sealed class WifiTransportClient : ITransportClient
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _pairingPin;
    private readonly int _connectTimeoutSeconds;
    private readonly int _heartbeatTimeoutSeconds;
    private readonly Channel<OutboundItem> _outbound = Channel.CreateUnbounded<OutboundItem>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private byte[]? _sessionAesKey;
    private CancellationTokenSource? _sessionCts;
    private Task? _sendTask;
    private Task? _recvTask;
    private Task? _heartbeatTask;
    private uint _sequence;
    private long _lastAckTicksUtc;
    private volatile bool _isConnected;

    private readonly record struct OutboundItem(byte[]? RawFrame, bool IsRelMove, short Dx, short Dy, uint TimestampMs);

    public bool IsConnected => _isConnected;
    public string TransportSummary => _isConnected ? $"Wi-Fi AES-GCM ({_host}:{_port})" : $"Wi-Fi ({_host}:{_port} Disconnected)";
    public AndroidDisplayInfo? DeviceDisplay { get; private set; }

    public event Action<AndroidDisplayInfo>? DeviceDisplayUpdated;
    public event Action<string>? ClipboardTextReceived;
    public event Action<int>? LatencyUpdated;
    public event Action<string>? Disconnected;
    public event Action<string>? DiagnosticLog;

    public WifiTransportClient(
        string host,
        int port,
        string pairingPin,
        int connectTimeoutSeconds = 6,
        int heartbeatTimeoutSeconds = 6)
    {
        _host = host.Trim();
        _port = port;
        _pairingPin = pairingPin.Trim();
        _connectTimeoutSeconds = Math.Clamp(connectTimeoutSeconds, 2, 30);
        _heartbeatTimeoutSeconds = Math.Clamp(heartbeatTimeoutSeconds, 3, 30);
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_host))
        {
            throw new ArgumentException("Wi-Fi host IP cannot be empty.");
        }

        _tcp = new TcpClient { NoDelay = true };
        using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectTimeout.CancelAfter(TimeSpan.FromSeconds(_connectTimeoutSeconds));
        await _tcp.ConnectAsync(_host, _port, connectTimeout.Token).ConfigureAwait(false);
        _stream = _tcp.GetStream();

        // Step 1: Unencrypted handshake frames for AUTH_CHALLENGE -> AUTH_RESPONSE -> AUTH_RESULT
        ProtocolFrame? challenge = await ProtocolCodec.ReadFrameAsync(_stream, connectTimeout.Token).ConfigureAwait(false);
        if (challenge == null || challenge.Type != MessageType.AuthChallenge || challenge.Payload.Length < 16)
        {
            throw new InvalidOperationException("Expected AUTH_CHALLENGE from Android Wi-Fi agent.");
        }

        byte[] serverNonce = challenge.Payload[..16];
        byte[] clientNonce = RandomNumberGenerator.GetBytes(16);
        byte[] hmac = ProtocolCrypto.ComputeAuthHmac(_pairingPin, serverNonce, clientNonce);
        byte[] authResp = ProtocolCodec.EncodeAuthResponse(NextSequence(), clientNonce, hmac);
        await _stream.WriteAsync(authResp, connectTimeout.Token).ConfigureAwait(false);
        await _stream.FlushAsync(connectTimeout.Token).ConfigureAwait(false);

        ProtocolFrame? authResult = await ProtocolCodec.ReadFrameAsync(_stream, connectTimeout.Token).ConfigureAwait(false);
        if (authResult == null || authResult.Type != MessageType.AuthResult || authResult.Payload.Length < 1 || authResult.Payload[0] != 1)
        {
            string reason = authResult is { Payload.Length: > 1 }
                ? Encoding.UTF8.GetString(authResult.Payload.AsSpan(1))
                : "Authentication rejected (check Pairing PIN).";
            throw new UnauthorizedAccessException(reason);
        }

        _sessionAesKey = ProtocolCrypto.DeriveSessionAesKey(_pairingPin, serverNonce, clientNonce);
        _sessionCts = new CancellationTokenSource();
        _lastAckTicksUtc = DateTime.UtcNow.Ticks;
        _isConnected = true;

        byte[] hello = ProtocolCodec.EncodeHello(NextSequence(), new HelloPayload(Environment.MachineName, "windows-host", "1"));
        await WriteEncryptedFrameAsync(hello, _sessionCts.Token).ConfigureAwait(false);
        await _stream.FlushAsync(_sessionCts.Token).ConfigureAwait(false);

        _sendTask = Task.Run(() => SenderLoopAsync(_sessionCts.Token));
        _recvTask = Task.Run(() => ReceiverLoopAsync(_sessionCts.Token));
        _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(_sessionCts.Token));

        DiagnosticLog?.Invoke($"Wi-Fi encrypted connection established with {_host}:{_port}.");
    }

    public ValueTask EnqueueFrameAsync(byte[] frame, CancellationToken cancellationToken = default)
    {
        if (!_isConnected) return ValueTask.CompletedTask;
        _outbound.Writer.TryWrite(new OutboundItem(frame, false, 0, 0, 0));
        return ValueTask.CompletedTask;
    }

    public ValueTask EnqueueMouseMoveRelAsync(short dx, short dy, uint timestampMs)
    {
        if (!_isConnected || (dx == 0 && dy == 0)) return ValueTask.CompletedTask;
        _outbound.Writer.TryWrite(new OutboundItem(null, true, dx, dy, timestampMs));
        return ValueTask.CompletedTask;
    }

    private async Task SenderLoopAsync(CancellationToken ct)
    {
        try
        {
            while (await _outbound.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                if (_stream == null) break;

                int accumDx = 0;
                int accumDy = 0;
                uint lastMoveTs = 0;
                bool hasPendingMove = false;

                while (_outbound.Reader.TryRead(out var item))
                {
                    if (item.IsRelMove)
                    {
                        accumDx += item.Dx;
                        accumDy += item.Dy;
                        lastMoveTs = item.TimestampMs;
                        hasPendingMove = true;
                        continue;
                    }

                    if (hasPendingMove)
                    {
                        await WriteCoalescedMoveAsync(accumDx, accumDy, lastMoveTs, ct).ConfigureAwait(false);
                        accumDx = 0;
                        accumDy = 0;
                        hasPendingMove = false;
                    }

                    if (item.RawFrame != null)
                    {
                        await WriteEncryptedFrameAsync(item.RawFrame, ct).ConfigureAwait(false);
                    }
                }

                if (hasPendingMove)
                {
                    await WriteCoalescedMoveAsync(accumDx, accumDy, lastMoveTs, ct).ConfigureAwait(false);
                }

                await _stream.FlushAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            HandleSessionFailure($"Wi-Fi send failed: {ex.Message}");
        }
    }

    private async Task WriteCoalescedMoveAsync(int dx, int dy, uint ts, CancellationToken ct)
    {
        while (dx != 0 || dy != 0)
        {
            short stepX = (short)Math.Clamp(dx, short.MinValue, short.MaxValue);
            short stepY = (short)Math.Clamp(dy, short.MinValue, short.MaxValue);
            byte[] frame = ProtocolCodec.EncodeMouseMoveRel(NextSequence(), stepX, stepY, ts);
            await WriteEncryptedFrameAsync(frame, ct).ConfigureAwait(false);
            dx -= stepX;
            dy -= stepY;
        }
    }

    private async Task WriteEncryptedFrameAsync(byte[] plainFrame, CancellationToken ct)
    {
        if (_stream == null || _sessionAesKey == null) return;
        byte[] sealedPacket = ProtocolCrypto.EncryptGcm(_sessionAesKey, plainFrame);
        byte[] envelope = new byte[4 + sealedPacket.Length];
        BinaryPrimitives.WriteInt32LittleEndian(envelope.AsSpan(0, 4), sealedPacket.Length);
        sealedPacket.CopyTo(envelope, 4);
        await _stream.WriteAsync(envelope, ct).ConfigureAwait(false);
    }

    private async Task<ProtocolFrame?> ReadEncryptedFrameAsync(CancellationToken ct)
    {
        if (_stream == null || _sessionAesKey == null) return null;
        byte[] lenBuf = new byte[4];
        if (!await ReadExactAsync(_stream, lenBuf, ct).ConfigureAwait(false))
        {
            return null;
        }

        int sealedLen = BinaryPrimitives.ReadInt32LittleEndian(lenBuf);
        if (sealedLen < 28 || sealedLen > ProtocolConstants.MaxPayloadBytes + 64)
        {
            throw new InvalidDataException($"Invalid encrypted envelope length: {sealedLen}");
        }

        byte[] sealedPacket = new byte[sealedLen];
        if (!await ReadExactAsync(_stream, sealedPacket, ct).ConfigureAwait(false))
        {
            return null;
        }

        byte[] plainFrame = ProtocolCrypto.DecryptGcm(_sessionAesKey, sealedPacket);
        using var ms = new MemoryStream(plainFrame, writable: false);
        return await ProtocolCodec.ReadFrameAsync(ms, ct).ConfigureAwait(false);
    }

    private async Task ReceiverLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                ProtocolFrame? frame = await ReadEncryptedFrameAsync(ct).ConfigureAwait(false);
                if (frame == null)
                {
                    HandleSessionFailure("Wi-Fi connection closed by Android.");
                    return;
                }

                Interlocked.Exchange(ref _lastAckTicksUtc, DateTime.UtcNow.Ticks);

                switch (frame.Type)
                {
                    case MessageType.HelloAck:
                        DiagnosticLog?.Invoke("Wi-Fi handshake acknowledged.");
                        break;
                    case MessageType.HeartbeatAck:
                    {
                        long sentTick = ProtocolCodec.DecodeHeartbeatTimestamp(frame.Payload);
                        if (sentTick > 0)
                        {
                            int rtt = (int)Math.Clamp(Environment.TickCount64 - sentTick, 0, 9999);
                            LatencyUpdated?.Invoke(rtt);
                        }
                        break;
                    }
                    case MessageType.DeviceMetrics:
                    {
                        var m = ProtocolCodec.DecodeDeviceMetrics(frame.Payload);
                        var info = new AndroidDisplayInfo(m.WidthPx, m.HeightPx, (ScreenRotation)m.Rotation, m.DensityDpi);
                        DeviceDisplay = info;
                        DeviceDisplayUpdated?.Invoke(info);
                        DiagnosticLog?.Invoke($"Android display: {info.WidthPx}x{info.HeightPx} rot={info.Rotation} dpi={info.DensityDpi}");
                        break;
                    }
                    case MessageType.ClipboardText:
                    {
                        var clip = ProtocolCodec.DecodeClipboardText(frame.Payload);
                        ClipboardTextReceived?.Invoke(clip.Text);
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            HandleSessionFailure($"Wi-Fi receive error: {ex.Message}");
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                long ageMs = (long)(DateTime.UtcNow - new DateTime(Interlocked.Read(ref _lastAckTicksUtc), DateTimeKind.Utc)).TotalMilliseconds;
                if (ageMs > _heartbeatTimeoutSeconds * 1000L)
                {
                    HandleSessionFailure("Wi-Fi heartbeat timeout.");
                    return;
                }

                await EnqueueFrameAsync(ProtocolCodec.EncodeHeartbeat(NextSequence()), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void HandleSessionFailure(string reason)
    {
        bool wasConnected = _isConnected;
        _isConnected = false;
        _sessionCts?.Cancel();
        if (wasConnected)
        {
            Disconnected?.Invoke(reason);
        }
    }

    private uint NextSequence() => Interlocked.Increment(ref _sequence);

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (read == 0) return false;
            offset += read;
        }
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        _isConnected = false;
        _sessionCts?.Cancel();
        _outbound.Writer.TryComplete();

        try { _stream?.Dispose(); } catch { }
        try { _tcp?.Dispose(); } catch { }

        if (_sendTask != null) await Task.WhenAny(_sendTask, Task.Delay(500)).ConfigureAwait(false);
        if (_recvTask != null) await Task.WhenAny(_recvTask, Task.Delay(500)).ConfigureAwait(false);
        if (_heartbeatTask != null) await Task.WhenAny(_heartbeatTask, Task.Delay(500)).ConfigureAwait(false);
    }
}
