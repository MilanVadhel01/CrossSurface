using CrossSurface.Core.Layout;

namespace CrossSurface.Transport;

public interface ITransportClient : IAsyncDisposable
{
    bool IsConnected { get; }
    string TransportSummary { get; }
    AndroidDisplayInfo? DeviceDisplay { get; }

    event Action<AndroidDisplayInfo>? DeviceDisplayUpdated;
    event Action<string>? ClipboardTextReceived;
    event Action<int>? LatencyUpdated;
    event Action<string>? Disconnected;
    event Action<string>? DiagnosticLog;

    Task ConnectAsync(CancellationToken cancellationToken);
    ValueTask EnqueueFrameAsync(byte[] frame, CancellationToken cancellationToken = default);
    ValueTask EnqueueMouseMoveRelAsync(short dx, short dy, uint timestampMs);
}
