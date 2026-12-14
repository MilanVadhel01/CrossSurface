using CrossSurface.Core.Layout;

namespace CrossSurface.Core.Tests;

public sealed class SideBySideBoundaryTrackerTests
{
    [Theory]
    [InlineData(SideEdge.Right, 1919, 540, 0.0, 0.5)]
    [InlineData(SideEdge.Left, 0, 540, 1.0, 0.5)]
    [InlineData(SideEdge.Bottom, 960, 1079, 0.5, 0.0)]
    [InlineData(SideEdge.Top, 960, 0, 0.5, 1.0)]
    public void AllFourEdges_TriggerEntryWithExpectedNormalizedCoords(
        SideEdge edge,
        int pointerX,
        int pointerY,
        double expectedNormX,
        double expectedNormY)
    {
        var monitor = new PhysicalRect(0, 0, 1920, 1080);
        var config = new SideBySideLayoutConfig("DISPLAY1", edge, 0.0, 1.0, 1.0);
        var android = new AndroidDisplayInfo(1080, 2400, ScreenRotation.Rotation0, 440);
        var tracker = new SideBySideBoundaryTracker(monitor, config, android);

        var decision = tracker.CheckWindowsPointerEntry(new PhysicalPoint(pointerX, pointerY), DateTime.UtcNow.Ticks);

        Assert.True(decision.ShouldEnter);
        Assert.InRange(decision.EntryNormX16 / 65535.0, expectedNormX - 0.01, expectedNormX + 0.01);
        Assert.InRange(decision.EntryNormY16 / 65535.0, expectedNormY - 0.01, expectedNormY + 0.01);
    }

    [Fact]
    public void RightEdge_EnterMoveInsideAndReturnLeft_RestoresWindowsAtAlignedY()
    {
        var monitor = new PhysicalRect(0, 0, 1920, 1080);
        var config = new SideBySideLayoutConfig("DISPLAY1", SideEdge.Right, 0.0, 1.0, 1.0);
        var android = new AndroidDisplayInfo(1080, 2400, ScreenRotation.Rotation0, 440);
        var tracker = new SideBySideBoundaryTracker(monitor, config, android, exitCooldownMs: 180);
        long t0 = DateTime.UtcNow.Ticks;

        var entry = tracker.CheckWindowsPointerEntry(new PhysicalPoint(1919, 540), t0);
        Assert.True(entry.ShouldEnter);

        // Move 200 HID dots right into Android (~360 px) -> still inside Android
        var stepIn = tracker.ApplyAndroidDelta(200, 0, t0 + 10_000);
        Assert.False(stepIn.Exited);

        // Move 300 HID dots left (~540 px) -> crosses x < 0 back to Windows
        var stepOut = tracker.ApplyAndroidDelta(-300, 0, t0 + 20_000);
        Assert.True(stepOut.Exited);
        Assert.Equal(1915, stepOut.ExitWindowsPoint.X);
        Assert.InRange(stepOut.ExitWindowsPoint.Y, 535, 545);
    }

    [Fact]
    public void AlignmentSpan_IgnoresEdgeOutsideConfiguredSegment()
    {
        var monitor = new PhysicalRect(0, 0, 1920, 1080);
        // Phone occupies middle 50% of right edge (Y = 270..810)
        var config = new SideBySideLayoutConfig("DISPLAY1", SideEdge.Right, 0.25, 0.50, 1.0);
        var tracker = new SideBySideBoundaryTracker(monitor, config);
        long now = DateTime.UtcNow.Ticks;

        Assert.False(tracker.CheckWindowsPointerEntry(new PhysicalPoint(1919, 100), now).ShouldEnter);
        Assert.True(tracker.CheckWindowsPointerEntry(new PhysicalPoint(1919, 540), now).ShouldEnter);
    }
}
