namespace CrossSurface.Core.Layout;

public enum OperatingMode
{
    PhysicalOverlay = 0,
    SideBySide = 1
}

public enum SideEdge
{
    Left = 0,
    Right = 1,
    Top = 2,
    Bottom = 3
}

public enum ScreenRotation
{
    Rotation0 = 0,
    Rotation90 = 1,
    Rotation180 = 2,
    Rotation270 = 3
}

public readonly record struct PhysicalPoint(int X, int Y);

public readonly record struct PhysicalRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;

    public bool Contains(int x, int y) =>
        Width > 0 && Height > 0 && x >= X && x < Right && y >= Y && y < Bottom;
}

public sealed record DisplayMonitorInfo(
    string DeviceName,
    PhysicalRect Bounds,
    PhysicalRect WorkArea,
    bool IsPrimary,
    uint DpiX,
    uint DpiY);

public sealed record AndroidDisplayInfo(
    int WidthPx,
    int HeightPx,
    ScreenRotation Rotation,
    int DensityDpi);

public sealed record OverlayLayoutConfig(
    PhysicalRect PhoneRegionOnWindows);

public sealed record SideBySideLayoutConfig(
    string TargetMonitorDeviceName,
    SideEdge Edge,
    double AlignmentOffsetRatio = 0.0,
    double EdgeSpanRatio = 1.0,
    double SensitivityScale = 1.0);
