using CrossSurface.Core.Layout;

namespace CrossSurface.Core.Tests;

public sealed class OverlayBoundaryTrackerTests
{
    [Fact]
    public void EntryMoveAndExit_PreservesContinuityAtCrossedEdge()
    {
        var rect = new PhysicalRect(200, 100, 300, 600);
        var tracker = new OverlayBoundaryTracker(rect, exitCooldownMs: 120);
        long t0 = DateTime.UtcNow.Ticks;

        // Outside -> no entry
        Assert.False(tracker.CheckWindowsPointerEntry(new PhysicalPoint(199, 250), t0).ShouldEnter);

        // Enter left edge at (200, 250)
        var entry = tracker.CheckWindowsPointerEntry(new PhysicalPoint(200, 250), t0);
        Assert.True(entry.ShouldEnter);
        Assert.Equal(0.0, entry.NormX, 3);
        Assert.Equal(0.25, entry.NormY, 3);

        // Move inside (+150, +150) -> (350, 400)
        var inside = tracker.ApplyAndroidDelta(150, 150, t0 + TimeSpan.FromMilliseconds(20).Ticks);
        Assert.False(inside.Exited);
        Assert.Equal(0.5, inside.NormX, 3);
        Assert.Equal(0.5, inside.NormY, 3);

        // Move past right edge (+200, 0) -> 550 >= 500 -> exits at right+1 = 501
        var exit = tracker.ApplyAndroidDelta(200, 0, t0 + TimeSpan.FromMilliseconds(40).Ticks);
        Assert.True(exit.Exited);
        Assert.Equal(501, exit.ExitBoundaryPoint.X);
        Assert.Equal(400, exit.ExitBoundaryPoint.Y);
    }

    [Fact]
    public void AntiBounceCooldown_PreventsImmediateReEntryRightAfterExit()
    {
        var rect = new PhysicalRect(100, 100, 200, 400);
        var tracker = new OverlayBoundaryTracker(rect, exitCooldownMs: 120);
        long t0 = DateTime.UtcNow.Ticks;

        tracker.MarkExitedNow(t0);

        // 30 ms later: still within cooldown -> suppressed
        Assert.False(tracker.CheckWindowsPointerEntry(new PhysicalPoint(110, 200), t0 + TimeSpan.FromMilliseconds(30).Ticks).ShouldEnter);

        // 150 ms later: cooldown elapsed -> enters cleanly
        Assert.True(tracker.CheckWindowsPointerEntry(new PhysicalPoint(110, 200), t0 + TimeSpan.FromMilliseconds(150).Ticks).ShouldEnter);
    }
}
