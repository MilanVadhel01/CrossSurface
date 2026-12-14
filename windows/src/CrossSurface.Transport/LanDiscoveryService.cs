using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace CrossSurface.Transport;

public sealed record DiscoveredAndroidDevice(string DeviceName, string IpAddress, int Port, int WidthPx, int HeightPx);

/// <summary>
/// Discovers CrossSurface Android agents on the local Wi-Fi LAN via UDP port 27191 beacons.
/// </summary>
public sealed class LanDiscoveryService : IDisposable
{
    public const int DiscoveryPort = 27191;
    private static readonly byte[] DiscoverProbe = Encoding.UTF8.GetBytes("CROSSSURFACE_DISCOVER_V1");

    private CancellationTokenSource? _cts;
    private UdpClient? _udp;

    public event Action<DiscoveredAndroidDevice>? DeviceDiscovered;

    public void Start()
    {
        if (_udp != null) return;
        _cts = new CancellationTokenSource();

        _udp = new UdpClient();
        _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        _udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
        _udp.EnableBroadcast = true;

        _ = Task.Run(() => ListenLoopAsync(_cts.Token));
        _ = Task.Run(() => ProbeLoopAsync(_cts.Token));
    }

    public void SendProbeNow()
    {
        try
        {
            _udp?.Send(DiscoverProbe, DiscoverProbe.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
        }
        catch
        {
        }
    }

    private async Task ProbeLoopAsync(CancellationToken ct)
    {
        try
        {
            SendProbeNow();
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(4));
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                SendProbeNow();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _udp != null)
            {
                UdpReceiveResult result = await _udp.ReceiveAsync(ct).ConfigureAwait(false);
                string text = Encoding.UTF8.GetString(result.Buffer);
                if (!text.StartsWith("{", StringComparison.Ordinal)) continue;

                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (!root.TryGetProperty("magic", out var magicProp) || magicProp.GetString() != "CrossSurface-Beacon")
                {
                    continue;
                }

                string name = root.TryGetProperty("deviceName", out var n) ? n.GetString() ?? "Android" : "Android";
                int port = root.TryGetProperty("port", out var p) ? p.GetInt32() : 27190;
                int w = root.TryGetProperty("width", out var wp) ? wp.GetInt32() : 0;
                int h = root.TryGetProperty("height", out var hp) ? hp.GetInt32() : 0;
                string ip = result.RemoteEndPoint.Address.ToString();

                DeviceDiscovered?.Invoke(new DiscoveredAndroidDevice(name, ip, port, w, h));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { _udp?.Dispose(); } catch { }
        _udp = null;
    }
}
