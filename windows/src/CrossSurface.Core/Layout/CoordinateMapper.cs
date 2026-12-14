namespace CrossSurface.Core.Layout;

/// <summary>
/// Pure coordinate transformation engine operating strictly in physical pixel space
/// to remain immune to Windows per-monitor DPI virtualization mismatches.
/// </summary>
public static class CoordinateMapper
{
    public static (double NormX, double NormY) MapWindowsToNormalizedOverlay(PhysicalPoint point, PhysicalRect overlayRect)
    {
        if (overlayRect.Width <= 0 || overlayRect.Height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(overlayRect), "Overlay rectangle must have positive dimensions.");
        }

        double u = Math.Clamp((double)(point.X - overlayRect.X) / overlayRect.Width, 0.0, 1.0);
        double v = Math.Clamp((double)(point.Y - overlayRect.Y) / overlayRect.Height, 0.0, 1.0);
        return (u, v);
    }

    public static (ushort NormX16, ushort NormY16) ToUInt16Normalized(double normX, double normY)
    {
        ushort x = (ushort)Math.Clamp((int)Math.Round(normX * 65535.0), 0, 65535);
        ushort y = (ushort)Math.Clamp((int)Math.Round(normY * 65535.0), 0, 65535);
        return (x, y);
    }

    public static (int AndroidX, int AndroidY) MapNormalizedToAndroidPixels(double normX, double normY, AndroidDisplayInfo android)
    {
        if (android.WidthPx <= 0 || android.HeightPx <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(android), "Android display dimensions must be positive.");
        }

        double u = Math.Clamp(normX, 0.0, 1.0);
        double v = Math.Clamp(normY, 0.0, 1.0);

        int px = Math.Clamp((int)Math.Round(u * (android.WidthPx - 1)), 0, android.WidthPx - 1);
        int py = Math.Clamp((int)Math.Round(v * (android.HeightPx - 1)), 0, android.HeightPx - 1);
        return (px, py);
    }

    public static PhysicalPoint MapNormalizedToWindowsOverlay(double normX, double normY, PhysicalRect overlayRect)
    {
        double u = Math.Clamp(normX, 0.0, 1.0);
        double v = Math.Clamp(normY, 0.0, 1.0);
        int x = overlayRect.X + (int)Math.Round(u * Math.Max(0, overlayRect.Width - 1));
        int y = overlayRect.Y + (int)Math.Round(v * Math.Max(0, overlayRect.Height - 1));
        return new PhysicalPoint(x, y);
    }
}
