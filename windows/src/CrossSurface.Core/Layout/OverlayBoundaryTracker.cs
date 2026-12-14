using CrossSurface.Core.Layout;

namespace CrossSurface.Core.Layout;

public sealed record OverlayEntryDecision(bool ShouldEnter, double NormX, double NormY, ushort NormX16, ushort NormY16);

public sealed record OverlayStepDecision(
    bool Exited,
    PhysicalPoint ExitBoundaryPoint,
    double NormX,
    double NormY,
    ushort NormX16,
    ushort NormY16);

/// <summary>
/// Manages spatial entry/exit detection and virtual-cursor continuity for Physical Overlay Mode.
/// Operates strictly in physical screen pixels.
/// </summary>
public sealed class OverlayBoundaryTracker
{
    private readonly long _exitCooldownTicks;
    private PhysicalRect _overlayRect;
    private double _virtualX;
    private double _virtualY;
    private long _lastExitTimestampTicks;

    public OverlayBoundaryTracker(PhysicalRect overlayRect, int exitCooldownMs = 120)
    {
        _overlayRect = overlayRect;
        _exitCooldownTicks = TimeSpan.FromMilliseconds(Math.Max(0, exitCooldownMs)).Ticks;
    }

    public PhysicalRect OverlayRect => _overlayRect;

    public void UpdateOverlayRect(PhysicalRect overlayRect)
    {
        _overlayRect = overlayRect;
    }

    public void ResetCooldown()
    {
        _lastExitTimestampTicks = 0;
    }

    public void MarkExitedNow(long utcTicks)
    {
        _lastExitTimestampTicks = utcTicks;
    }

    public OverlayEntryDecision CheckWindowsPointerEntry(PhysicalPoint windowsPoint, long utcTicks)
    {
        if (_overlayRect.Width <= 0 || _overlayRect.Height <= 0)
        {
            return new OverlayEntryDecision(false, 0, 0, 0, 0);
        }

        if (utcTicks - _lastExitTimestampTicks < _exitCooldownTicks)
        {
            return new OverlayEntryDecision(false, 0, 0, 0, 0);
        }

        if (!_overlayRect.Contains(windowsPoint.X, windowsPoint.Y))
        {
            return new OverlayEntryDecision(false, 0, 0, 0, 0);
        }

        _virtualX = windowsPoint.X;
        _virtualY = windowsPoint.Y;

        var (u, v) = CoordinateMapper.MapWindowsToNormalizedOverlay(windowsPoint, _overlayRect);
        var (u16, v16) = CoordinateMapper.ToUInt16Normalized(u, v);
        return new OverlayEntryDecision(true, u, v, u16, v16);
    }

    public OverlayStepDecision ApplyAndroidDelta(int deltaX, int deltaY, long utcTicks)
    {
        double prevX = _virtualX;
        double prevY = _virtualY;
        double nextX = prevX + deltaX;
        double nextY = prevY + deltaY;

        int roundedX = (int)Math.Round(nextX);
        int roundedY = (int)Math.Round(nextY);

        if (_overlayRect.Contains(roundedX, roundedY))
        {
            _virtualX = nextX;
            _virtualY = nextY;
            var (u, v) = CoordinateMapper.MapWindowsToNormalizedOverlay(new PhysicalPoint(roundedX, roundedY), _overlayRect);
            var (u16, v16) = CoordinateMapper.ToUInt16Normalized(u, v);
            return new OverlayStepDecision(false, new PhysicalPoint(roundedX, roundedY), u, v, u16, v16);
        }

        // Compute the nearest point just outside the crossed edge so Windows resumes smoothly
        // without immediately re-triggering entry on the boundary pixel.
        int exitX = roundedX;
        int exitY = roundedY;

        if (exitX < _overlayRect.X) exitX = _overlayRect.X - 2;
        else if (exitX >= _overlayRect.Right) exitX = _overlayRect.Right + 1;

        if (exitY < _overlayRect.Y) exitY = _overlayRect.Y - 2;
        else if (exitY >= _overlayRect.Bottom) exitY = _overlayRect.Bottom + 1;

        _lastExitTimestampTicks = utcTicks;
        return new OverlayStepDecision(true, new PhysicalPoint(exitX, exitY), 0, 0, 0, 0);
    }

    public PhysicalPoint GetCurrentVirtualPoint() =>
        new((int)Math.Round(_virtualX), (int)Math.Round(_virtualY));
}
