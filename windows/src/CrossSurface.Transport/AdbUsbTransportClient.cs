using System.Diagnostics;
using System.Net.Sockets;
using System.Threading.Channels;
using CrossSurface.Core.Layout;
using CrossSurface.Core.Protocol;

namespace CrossSurface.Transport;

/// <summary>
/// Connects to the Android CrossSurface UHID agent over USB using adb forward,
/// carrying the transport-independent CrossSurface Binary Protocol v1.
/// </summary>
public sealed class AdbUsbTransportClient : ITransportClient
{
    private const int LocalPort = 27189;
    private const string RemoteJarPath = "/data/local/tmp/crosssurface-agent.jar";

    private readonly string _agentJarPath;
    private readonly string? _adbPath;
    private readonly Channel<OutboundItem> _outbound = Channel.CreateUnbounded<OutboundItem>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private Process? _agentProcess;
    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private CancellationTokenSource? _sessionCts;
    private Task? _sendTask;
    private Task? _recvTask;
    private Task? _heartbeatTask;
    private uint _sequence;
    private long _lastAckTicksUtc;
    private volatile bool _isConnected;

    private readonly record struct OutboundItem(byte[]? RawFrame, bool IsRelMove, short Dx, short Dy, uint TimestampMs);

    public bool IsConnected => _isConnected;
    public string TransportSummary => _isConnected ? "USB ADB (localabstract:crosssurface)" : "USB ADB (Disconnected)";
    public AndroidDisplayInfo? DeviceDisplay { get; private set; }

    public event Action<AndroidDisplayInfo>? DeviceDisplayUpdated;
    public event Action<string>? ClipboardTextReceived;
    public event Action<int>? LatencyUpdated;
    public event Action<string>? Disconnected;
    public event Action<string>? DiagnosticLog;

    public AdbUsbTransportClient(string? agentJarPath = null, string? adbPath = null)
    {
        _adbPath = adbPath ?? ResolveAdbPath();
        _agentJarPath = agentJarPath ?? ResolveAgentJarPath();
    }

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_adbPath) || !File.Exists(_adbPath))
        {
            throw new FileNotFoundException("adb.exe was not found. Ensure Android platform-tools are installed.");
        }

        if (!File.Exists(_agentJarPath))
        {
            throw new FileNotFoundException($"Android agent jar not found at '{_agentJarPath}'. Run scripts/build-agent.ps1 first.");
        }

        await RunAdbCommandAsync(_adbPath, "wait-for-device", cancellationToken).ConfigureAwait(false);
        DiagnosticLog?.Invoke($"Pushing agent jar to {RemoteJarPath}...");
        await RunAdbCommandAsync(_adbPath, $"push \"{_agentJarPath}\" {RemoteJarPath}", cancellationToken).ConfigureAwait(false);

        // Terminate any lingering instance from an abrupt shutdown.
        _ = await TryRunAdbCommandAsync(_adbPath, "shell pkill -f com.crosssurface.agent.Main", cancellationToken).ConfigureAwait(false);

        StartRemoteAgent(_adbPath);
        await Task.Delay(350, cancellationToken).ConfigureAwait(false);

        await RunAdbCommandAsync(_adbPath, $"forward tcp:{LocalPort} localabstract:crosssurface", cancellationToken).ConfigureAwait(false);

        _tcp = new TcpClient { NoDelay = true };
        await ConnectWithRetryAsync(_tcp, "127.0.0.1", LocalPort, cancellationToken).ConfigureAwait(false);
        _stream = _tcp.GetStream();

        _sessionCts = new CancellationTokenSource();
        _lastAckTicksUtc = DateTime.UtcNow.Ticks;
        _isConnected = true;

        byte[] helloBytes = ProtocolCodec.EncodeHello(
            NextSequence(),
            new HelloPayload(Environment.MachineName, "windows-host", "1"));
        await _stream.WriteAsync(helloBytes, cancellationToken).ConfigureAwait(false);
        await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        _sendTask = Task.Run(() => SenderLoopAsync(_sessionCts.Token));
        _recvTask = Task.Run(() => ReceiverLoopAsync(_sessionCts.Token));
        _heartbeatTask = Task.Run(() => HeartbeatLoopAsync(_sessionCts.Token));

        DiagnosticLog?.Invoke("USB ADB transport connected on 127.0.0.1:27189.");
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
                        await _stream.WriteAsync(item.RawFrame, ct).ConfigureAwait(false);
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
            HandleSessionFailure($"USB send failed: {ex.Message}");
        }
    }

    private async Task WriteCoalescedMoveAsync(int dx, int dy, uint ts, CancellationToken ct)
    {
        if (_stream == null) return;
        while (dx != 0 || dy != 0)
        {
            short stepX = (short)Math.Clamp(dx, short.MinValue, short.MaxValue);
            short stepY = (short)Math.Clamp(dy, short.MinValue, short.MaxValue);
            byte[] frame = ProtocolCodec.EncodeMouseMoveRel(NextSequence(), stepX, stepY, ts);
            await _stream.WriteAsync(frame, ct).ConfigureAwait(false);
            dx -= stepX;
            dy -= stepY;
        }
    }

    private async Task ReceiverLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _stream != null)
            {
                ProtocolFrame? frame = await ProtocolCodec.ReadFrameAsync(_stream, ct).ConfigureAwait(false);
                if (frame == null)
                {
                    HandleSessionFailure("Android agent closed connection.");
                    return;
                }

                Interlocked.Exchange(ref _lastAckTicksUtc, DateTime.UtcNow.Ticks);

                switch (frame.Type)
                {
                    case MessageType.HelloAck:
                        DiagnosticLog?.Invoke("Android agent handshake acknowledged.");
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
                        DiagnosticLog?.Invoke($"Android display: {info.WidthPx}x{info.HeightPx} rot={info.Rotation} dpi={info.DensityDpi} uhid={m.UhidAvailable}");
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
            HandleSessionFailure($"USB receive error: {ex.Message}");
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
                if (ageMs > 6000)
                {
                    HandleSessionFailure("Android agent heartbeat timeout.");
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

    private void StartRemoteAgent(string adbPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = adbPath,
            Arguments = $"shell CLASSPATH={RemoteJarPath} app_process /system/bin com.crosssurface.agent.Main",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        _agentProcess = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start adb app_process.");
        _agentProcess.OutputDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) DiagnosticLog?.Invoke($"[Agent] {e.Data}");
        };
        _agentProcess.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) DiagnosticLog?.Invoke($"[AgentErr] {e.Data}");
        };
        _agentProcess.BeginOutputReadLine();
        _agentProcess.BeginErrorReadLine();
    }

    private uint NextSequence() => Interlocked.Increment(ref _sequence);

    private static async Task ConnectWithRetryAsync(TcpClient client, string host, int port, CancellationToken ct)
    {
        Exception? last = null;
        for (int i = 0; i < 10; i++)
        {
            try
            {
                await client.ConnectAsync(host, port, ct).ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (i < 9)
            {
                last = ex;
                await Task.Delay(150, ct).ConfigureAwait(false);
            }
        }
        throw last ?? new SocketException();
    }

    private static async Task RunAdbCommandAsync(string adbPath, string args, CancellationToken ct)
    {
        var (exitCode, output) = await TryRunAdbCommandAsync(adbPath, args, ct).ConfigureAwait(false);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"adb {args} failed (exit {exitCode}): {output}");
        }
    }

    private static async Task<(int ExitCode, string Output)> TryRunAdbCommandAsync(string adbPath, string args, CancellationToken ct)
    {
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = adbPath,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        }) ?? throw new InvalidOperationException($"Unable to start {adbPath}");

        string stdout = await proc.StandardOutput.ReadToEndAsync(ct).ConfigureAwait(false);
        string stderr = await proc.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        return (proc.ExitCode, (stdout + "\n" + stderr).Trim());
    }

    public static async Task<string?> ProvisionDetachedWifiAgentAsync(
        string pairingPin,
        int wifiPort,
        Action<string>? log = null,
        CancellationToken ct = default)
    {
        string? adbPath = ResolveAdbPath();
        if (string.IsNullOrEmpty(adbPath) || !File.Exists(adbPath))
        {
            throw new FileNotFoundException("adb.exe was not found.");
        }

        string jarPath = ResolveAgentJarPath();
        if (!File.Exists(jarPath))
        {
            throw new FileNotFoundException($"Android agent jar not found at '{jarPath}'.");
        }

        await RunAdbCommandAsync(adbPath, "wait-for-device", ct).ConfigureAwait(false);
        await RunAdbCommandAsync(adbPath, $"push \"{jarPath}\" {RemoteJarPath}", ct).ConfigureAwait(false);
        _ = await TryRunAdbCommandAsync(adbPath, "shell pkill -f com.crosssurface.agent.Main", ct).ConfigureAwait(false);

        string launchCmd = $"shell \"nohup sh -c 'CLASSPATH={RemoteJarPath} app_process /system/bin com.crosssurface.agent.Main --wifi-port={wifiPort} --pin={pairingPin}' >/data/local/tmp/crosssurface-wifi.log 2>&1 </dev/null &\"";
        _ = await TryRunAdbCommandAsync(adbPath, launchCmd, ct).ConfigureAwait(false);
        await Task.Delay(500, ct).ConfigureAwait(false);

        // Read the phone's current Wi-Fi IPv4 address.
        var (_, ipOut) = await TryRunAdbCommandAsync(adbPath, "shell ip -f inet addr show wlan0", ct).ConfigureAwait(false);
        string? detectedIp = ParseIpv4FromIpAddr(ipOut);
        log?.Invoke(detectedIp != null
            ? $"Wi-Fi agent started on {detectedIp}:{wifiPort} (you can unplug USB)."
            : $"Wi-Fi agent started on port {wifiPort} (check phone Wi-Fi IP).");
        return detectedIp;
    }

    private static string? ParseIpv4FromIpAddr(string output)
    {
        foreach (string line in output.Split('\n'))
        {
            string trimmed = line.Trim();
            if (!trimmed.StartsWith("inet ", StringComparison.Ordinal)) continue;
            string[] parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                string cidr = parts[1];
                int slash = cidr.IndexOf('/');
                return slash > 0 ? cidr[..slash] : cidr;
            }
        }
        return null;
    }

    private static string? ResolveAdbPath()
    {
        string localSdk = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Android", "Sdk", "platform-tools", "adb.exe");
        if (File.Exists(localSdk)) return localSdk;

        string? androidHome = Environment.GetEnvironmentVariable("ANDROID_HOME");
        if (!string.IsNullOrEmpty(androidHome))
        {
            string candidate = Path.Combine(androidHome, "platform-tools", "adb.exe");
            if (File.Exists(candidate)) return candidate;
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string dir in pathEnv.Split(Path.PathSeparator))
            {
                string candidate = Path.Combine(dir.Trim(), "adb.exe");
                if (File.Exists(candidate)) return candidate;
            }
        }

        return TryExtractEmbeddedAdb();
    }

    private static string ResolveAgentJarPath()
    {
        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        [
            Path.Combine(baseDir, "crosssurface-agent.jar"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "..", "android-agent", "bin", "crosssurface-agent.jar")),
            Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "android-agent", "bin", "crosssurface-agent.jar")),
            Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "..", "android-agent", "bin", "crosssurface-agent.jar"))
        ];

        string? existing = candidates.FirstOrDefault(File.Exists);
        if (existing != null) return existing;

        return TryExtractEmbeddedAsset(
            "CrossSurface.Assets.crosssurface-agent.jar",
            Path.Combine(GetRuntimeCacheDir(), "crosssurface-agent.jar")) ?? candidates[0];
    }

    private static string? TryExtractEmbeddedAdb()
    {
        var asm = typeof(AdbUsbTransportClient).Assembly;
        const string prefix = "CrossSurface.Assets.adb.";
        string[] names = asm.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (names.Length == 0) return null;

        string toolsDir = Path.Combine(GetRuntimeCacheDir(), "platform-tools");
        Directory.CreateDirectory(toolsDir);

        string? adbPath = null;
        foreach (string resName in names)
        {
            string fileName = resName[prefix.Length..];
            string dest = Path.Combine(toolsDir, fileName);
            _ = TryExtractEmbeddedAsset(resName, dest);
            if (fileName.Equals("adb.exe", StringComparison.OrdinalIgnoreCase))
            {
                adbPath = dest;
            }
        }

        return adbPath != null && File.Exists(adbPath) ? adbPath : null;
    }

    private static string? TryExtractEmbeddedAsset(string resourceName, string destPath)
    {
        try
        {
            var asm = typeof(AdbUsbTransportClient).Assembly;
            using Stream? stream = asm.GetManifestResourceStream(resourceName);
            if (stream == null) return null;

            string? dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            if (!File.Exists(destPath) || new FileInfo(destPath).Length != stream.Length)
            {
                using var fs = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                stream.CopyTo(fs);
            }
            return destPath;
        }
        catch
        {
            return File.Exists(destPath) ? destPath : null;
        }
    }

    private static string GetRuntimeCacheDir() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CrossSurface",
        "runtime");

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

        try
        {
            if (_agentProcess is { HasExited: false })
            {
                _agentProcess.Kill(true);
            }
            _agentProcess?.Dispose();
        }
        catch { }

        if (!string.IsNullOrEmpty(_adbPath))
        {
            try
            {
                using var cts = new CancellationTokenSource(1000);
                _ = await TryRunAdbCommandAsync(_adbPath, $"forward --remove tcp:{LocalPort}", cts.Token).ConfigureAwait(false);
            }
            catch { }
        }
    }
}
