using Microsoft.Win32;

namespace CrossSurface.App.Config;

public static class StartupManager
{
    private const string RunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "CrossSurface";

    public static void ApplyStartupPreference(bool enabled, bool startMinimized)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key == null) return;

            if (!enabled)
            {
                key.DeleteValue(AppValueName, throwOnMissingValue: false);
                return;
            }

            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return;

            string cmd = startMinimized ? $"\"{exePath}\" --minimized" : $"\"{exePath}\"";
            key.SetValue(AppValueName, cmd, RegistryValueKind.String);
        }
        catch
        {
        }
    }
}
