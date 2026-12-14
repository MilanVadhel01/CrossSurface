using CrossSurface.Core.Layout;

namespace CrossSurface.Core.Settings;

public enum AutoConnectMode
{
    None = 0,
    Usb = 1,
    Wifi = 2
}

public enum EmergencyHotkeyPreset
{
    CtrlAltShiftEsc = 0,
    CtrlAltPause = 1,
    CtrlShiftF12 = 2
}

public enum AppLogLevel
{
    Debug = 0,
    Info = 1,
    Warn = 2,
    Error = 3
}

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

    // Milestone 7 Polish Settings
    public bool LaunchOnWindowsStartup { get; set; } = false;
    public bool StartMinimized { get; set; } = false;
    public bool MinimizeToTrayOnClose { get; set; } = false;
    public AutoConnectMode PreferredAutoConnect { get; set; } = AutoConnectMode.None;
    public EmergencyHotkeyPreset EmergencyHotkey { get; set; } = EmergencyHotkeyPreset.CtrlAltShiftEsc;
    public double MouseSensitivityMultiplier { get; set; } = 1.0;
    public int ConnectionTimeoutSeconds { get; set; } = 6;
    public int HeartbeatTimeoutSeconds { get; set; } = 6;
    public AppLogLevel LogLevel { get; set; } = AppLogLevel.Info;
}
