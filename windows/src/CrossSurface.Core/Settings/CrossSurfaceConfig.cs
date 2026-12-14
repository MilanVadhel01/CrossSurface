using CrossSurface.Core.Layout;

namespace CrossSurface.Core.Settings;

public sealed class CrossSurfaceConfig
{
    public OperatingMode ActiveMode { get; set; } = OperatingMode.PhysicalOverlay;
    public bool EnableBoundarySwitching { get; set; } = true;
    public bool EnableClipboardSync { get; set; } = true;

    public PhysicalRect OverlayRegion { get; set; } = new(160, 140, 320, 720);
    public double OverlayPointerGain { get; set; } = 1.0;
    public bool UseAbsoluteOverlayPointer { get; set; } = false;

    public SideEdge SideEdge { get; set; } = SideEdge.Right;
    public string SideTargetMonitor { get; set; } = string.Empty;
    public double SideAlignmentOffsetRatio { get; set; } = 0.0;
    public double SideEdgeSpanRatio { get; set; } = 1.0;
    public double SideSensitivityScale { get; set; } = 1.0;

    public string WifiHost { get; set; } = string.Empty;
    public int WifiPort { get; set; } = 27190;
    public string WifiPairingPin { get; set; } = "482910";
    public bool AutoReconnectWifi { get; set; } = true;
}
