using System.Runtime.InteropServices;
using CrossSurface.Core.Layout;

namespace CrossSurface.Win32;

public static class DpiMonitorEnumerator
{
    public static IReadOnlyList<DisplayMonitorInfo> GetMonitors()
    {
        var list = new List<DisplayMonitorInfo>();

        NativeMethods.EnumDisplayMonitors(
            IntPtr.Zero,
            IntPtr.Zero,
            (IntPtr hMonitor, IntPtr _, ref NativeMethods.RECT _, IntPtr _) =>
            {
                var mi = new NativeMethods.MONITORINFOEXW
                {
                    cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFOEXW>()
                };

                if (!NativeMethods.GetMonitorInfoW(hMonitor, ref mi))
                {
                    return true;
                }

                uint dpiX = 96;
                uint dpiY = 96;
                try
                {
                    _ = NativeMethods.GetDpiForMonitor(hMonitor, NativeMethods.MDT_EFFECTIVE_DPI, out dpiX, out dpiY);
                }
                catch
                {
                    dpiX = 96;
                    dpiY = 96;
                }

                var bounds = new PhysicalRect(
                    mi.rcMonitor.Left,
                    mi.rcMonitor.Top,
                    mi.rcMonitor.Right - mi.rcMonitor.Left,
                    mi.rcMonitor.Bottom - mi.rcMonitor.Top);

                var work = new PhysicalRect(
                    mi.rcWork.Left,
                    mi.rcWork.Top,
                    mi.rcWork.Right - mi.rcWork.Left,
                    mi.rcWork.Bottom - mi.rcWork.Top);

                bool isPrimary = (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0;
                list.Add(new DisplayMonitorInfo(mi.szDevice, bounds, work, isPrimary, dpiX, dpiY));
                return true;
            },
            IntPtr.Zero);

        return list;
    }
}
