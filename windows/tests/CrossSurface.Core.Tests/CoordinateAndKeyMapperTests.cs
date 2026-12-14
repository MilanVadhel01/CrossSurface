using CrossSurface.Core.Input;
using CrossSurface.Core.Layout;

namespace CrossSurface.Core.Tests;

public sealed class CoordinateAndKeyMapperTests
{
    [Fact]
    public void OverlayMapping_MapsPhysicalRectToAndroidDisplay_IncludingNegativeMonitorCoords()
    {
        var rect = new PhysicalRect(-1000, 100, 300, 600);
        var android = new AndroidDisplayInfo(1080, 2436, ScreenRotation.Rotation0, 440);

        var (u, v) = CoordinateMapper.MapWindowsToNormalizedOverlay(new PhysicalPoint(-850, 400), rect);
        var (ax, ay) = CoordinateMapper.MapNormalizedToAndroidPixels(u, v, android);

        Assert.Equal(0.5, u, 3);
        Assert.Equal(0.5, v, 3);
        Assert.InRange(ax, 538, 540);
        Assert.InRange(ay, 1217, 1218);
    }

    [Fact]
    public void HidKeyMapper_MapsStandardKeysAndModifiers()
    {
        Assert.True(HidKeyMapper.TryGetHidUsage(0x41, false, out byte aUsage));
        Assert.Equal(0x04, aUsage);

        Assert.True(HidKeyMapper.TryGetHidUsage(0x0D, false, out byte enterUsage));
        Assert.Equal(0x28, enterUsage);

        Assert.Equal(HidModifierMask.LeftControl, HidKeyMapper.GetModifierMaskForVk(0xA2, false));
        Assert.Equal(HidModifierMask.RightAlt, HidKeyMapper.GetModifierMaskForVk(0x12, true));
    }
}
