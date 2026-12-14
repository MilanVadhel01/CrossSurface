namespace CrossSurface.Core.Layout;

public sealed record SideEntryDecision(
    bool ShouldEnter,
    double EdgeNormalizedT,
    ushort EntryNormX16,
    ushort EntryNormY16);

public sealed record SideStepDecision(
    bool Exited,
    PhysicalPoint ExitWindowsPoint);

/// <summary>
/// Manages edge boundary detection and relative coordinate continuation for Side-by-Side Mode
/// across Left, Right, Top, and Bottom layouts on single or multi-monitor setups.
/// </summary>
public sealed class SideBySideBoundaryTracker
{
    private const double EmpiricalAndroidPixelsPerHidDot = 1.8;
    private const int TriggerMarginPx = 2;

    private readonly long _exitCooldownTicks;
    private PhysicalRect _monitorBounds;
    private SideBySideLayoutConfig _config;
    private AndroidDisplayInfo _androidDisplay;

    private double _estAndroidX;
    private double _estAndroidY;
    private long _lastExitTimestampTicks;

    public SideBySideBoundaryTracker(
        PhysicalRect monitorBounds,
        SideBySideLayoutConfig config,
        AndroidDisplayInfo? androidDisplay = null,
        int exitCooldownMs = 180)
    {
        _monitorBounds = monitorBounds;
        _config = config;
        _androidDisplay = androidDisplay ?? new AndroidDisplayInfo(1080, 2400, ScreenRotation.Rotation0, 440);
        _exitCooldownTicks = TimeSpan.FromMilliseconds(Math.Max(0, exitCooldownMs)).Ticks;
    }

    public void UpdateConfiguration(PhysicalRect monitorBounds, SideBySideLayoutConfig config, AndroidDisplayInfo? androidDisplay)
    {
        _monitorBounds = monitorBounds;
        _config = config;
        if (androidDisplay != null)
        {
            _androidDisplay = androidDisplay;
        }
    }

    public void MarkExitedNow(long utcTicks) => _lastExitTimestampTicks = utcTicks;

    public SideEntryDecision CheckWindowsPointerEntry(PhysicalPoint pt, long utcTicks)
    {
        if (_monitorBounds.Width <= 0 || _monitorBounds.Height <= 0)
        {
            return new SideEntryDecision(false, 0, 0, 0);
        }

        if (utcTicks - _lastExitTimestampTicks < _exitCooldownTicks)
        {
            return new SideEntryDecision(false, 0, 0, 0);
        }

        var (spanStart, spanLength) = GetSpanBounds();
        if (spanLength <= 0)
        {
            return new SideEntryDecision(false, 0, 0, 0);
        }

        bool triggered = false;
        double t = 0.5;
        double normX = 0.0;
        double normY = 0.0;

        switch (_config.Edge)
        {
            case SideEdge.Right:
                if (pt.X >= _monitorBounds.Right - TriggerMarginPx &&
                    pt.X <= _monitorBounds.Right &&
                    pt.Y >= spanStart && pt.Y <= spanStart + spanLength)
                {
                    triggered = true;
                    t = Math.Clamp((pt.Y - spanStart) / spanLength, 0.0, 1.0);
                    normX = 0.0;
                    normY = t;
                }
                break;

            case SideEdge.Left:
                if (pt.X >= _monitorBounds.X &&
                    pt.X <= _monitorBounds.X + TriggerMarginPx - 1 &&
                    pt.Y >= spanStart && pt.Y <= spanStart + spanLength)
                {
                    triggered = true;
                    t = Math.Clamp((pt.Y - spanStart) / spanLength, 0.0, 1.0);
                    normX = 1.0;
                    normY = t;
                }
                break;

            case SideEdge.Bottom:
                if (pt.Y >= _monitorBounds.Bottom - TriggerMarginPx &&
                    pt.Y <= _monitorBounds.Bottom &&
                    pt.X >= spanStart && pt.X <= spanStart + spanLength)
                {
                    triggered = true;
                    t = Math.Clamp((pt.X - spanStart) / spanLength, 0.0, 1.0);
                    normX = t;
                    normY = 0.0;
                }
                break;

            case SideEdge.Top:
                if (pt.Y >= _monitorBounds.Y &&
                    pt.Y <= _monitorBounds.Y + TriggerMarginPx - 1 &&
                    pt.X >= spanStart && pt.X <= spanStart + spanLength)
                {
                    triggered = true;
                    t = Math.Clamp((pt.X - spanStart) / spanLength, 0.0, 1.0);
                    normX = t;
                    normY = 1.0;
                }
                break;
        }

        if (!triggered)
        {
            return new SideEntryDecision(false, 0, 0, 0);
        }

        _estAndroidX = normX * Math.Max(1, _androidDisplay.WidthPx - 1);
        _estAndroidY = normY * Math.Max(1, _androidDisplay.HeightPx - 1);

        var (x16, y16) = CoordinateMapper.ToUInt16Normalized(normX, normY);
        return new SideEntryDecision(true, t, x16, y16);
    }

    public SideStepDecision ApplyAndroidDelta(double scaledDeltaX, double scaledDeltaY, long utcTicks)
    {
        double maxX = Math.Max(1, _androidDisplay.WidthPx - 1);
        double maxY = Math.Max(1, _androidDisplay.HeightPx - 1);

        _estAndroidX += scaledDeltaX * EmpiricalAndroidPixelsPerHidDot;
        _estAndroidY += scaledDeltaY * EmpiricalAndroidPixelsPerHidDot;

        var (spanStart, spanLength) = GetSpanBounds();

        switch (_config.Edge)
        {
            case SideEdge.Right:
                _estAndroidX = Math.Min(_estAndroidX, maxX);
                _estAndroidY = Math.Clamp(_estAndroidY, 0, maxY);
                if (_estAndroidX < 0)
                {
                    double t = _estAndroidY / maxY;
                    int exitY = (int)Math.Round(spanStart + t * spanLength);
                    _lastExitTimestampTicks = utcTicks;
                    return new SideStepDecision(true, new PhysicalPoint(_monitorBounds.Right - 5, Math.Clamp(exitY, _monitorBounds.Y, _monitorBounds.Bottom - 1)));
                }
                break;

            case SideEdge.Left:
                _estAndroidX = Math.Max(_estAndroidX, 0);
                _estAndroidY = Math.Clamp(_estAndroidY, 0, maxY);
                if (_estAndroidX > maxX)
                {
                    double t = _estAndroidY / maxY;
                    int exitY = (int)Math.Round(spanStart + t * spanLength);
                    _lastExitTimestampTicks = utcTicks;
                    return new SideStepDecision(true, new PhysicalPoint(_monitorBounds.X + 4, Math.Clamp(exitY, _monitorBounds.Y, _monitorBounds.Bottom - 1)));
                }
                break;

            case SideEdge.Bottom:
                _estAndroidX = Math.Clamp(_estAndroidX, 0, maxX);
                _estAndroidY = Math.Min(_estAndroidY, maxY);
                if (_estAndroidY < 0)
                {
                    double t = _estAndroidX / maxX;
                    int exitX = (int)Math.Round(spanStart + t * spanWidthFallback(spanLength));
                    _lastExitTimestampTicks = utcTicks;
                    return new SideStepDecision(true, new PhysicalPoint(Math.Clamp(exitX, _monitorBounds.X, _monitorBounds.Right - 1), _monitorBounds.Bottom - 5));
                }
                break;

            case SideEdge.Top:
                _estAndroidX = Math.Clamp(_estAndroidX, 0, maxX);
                _estAndroidY = Math.Max(_estAndroidY, 0);
                if (_estAndroidY > maxY)
                {
                    double t = _estAndroidX / maxX;
                    int exitX = (int)Math.Round(spanStart + t * spanWidthFallback(spanLength));
                    _lastExitTimestampTicks = utcTicks;
                    return new SideStepDecision(true, new PhysicalPoint(Math.Clamp(exitX, _monitorBounds.X, _monitorBounds.Right - 1), _monitorBounds.Y + 4));
                }
                break;
        }

        return new SideStepDecision(false, default);
    }

    private (double Start, double Length) GetSpanBounds()
    {
        double offset = Math.Clamp(_config.AlignmentOffsetRatio, 0.0, 0.9);
        double span = Math.Clamp(_config.EdgeSpanRatio, 0.1, 1.0 - offset);

        if (_config.Edge is SideEdge.Left or SideEdge.Right)
        {
            return (_monitorBounds.Y + offset * _monitorBounds.Height, span * _monitorBounds.Height);
        }

        return (_monitorBounds.X + offset * _monitorBounds.Width, span * _monitorBounds.Width);
    }

    private static double spanWidthFallback(double len) => Math.Max(1.0, len);
}
