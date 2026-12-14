using System.Diagnostics;
using System.IO;
using System.Windows;
using CrossSurface.App.Diagnostics;
using CrossSurface.Core.Settings;

namespace CrossSurface.App;

public partial class SettingsWindow : Window
{
    private readonly CrossSurfaceConfig _config;
    private bool _initializing = true;

    public bool Saved { get; private set; }

    public SettingsWindow(CrossSurfaceConfig config)
    {
        _config = config;
        InitializeComponent();

        Loaded += (_, _) =>
        {
            _initializing = true;
            LaunchStartupCheck.IsChecked = _config.LaunchOnWindowsStartup;
            StartMinimizedCheck.IsChecked = _config.StartMinimized;
            MinimizeToTrayCheck.IsChecked = _config.MinimizeToTrayOnClose;
            AutoConnectCombo.SelectedIndex = (int)_config.PreferredAutoConnect;
            AutoReconnectCheck.IsChecked = _config.AutoReconnectWifi;
            ConnectTimeoutBox.Text = _config.ConnectionTimeoutSeconds.ToString();
            HeartbeatTimeoutBox.Text = _config.HeartbeatTimeoutSeconds.ToString();
            EmergencyHotkeyCombo.SelectedIndex = (int)_config.EmergencyHotkey;
            SensitivitySlider.Value = Math.Clamp(_config.MouseSensitivityMultiplier, 0.4, 2.5);
            SensitivityValueText.Text = $"{SensitivitySlider.Value:0.00}x";
            ClipboardSyncCheck.IsChecked = _config.EnableClipboardSync;
            LogLevelCombo.SelectedIndex = (int)_config.LogLevel;
            _initializing = false;
        };
    }

    private void OnSensitivityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_initializing || !IsLoaded) return;
        SensitivityValueText.Text = $"{e.NewValue:0.00}x";
    }

    private void OnOpenLogsClick(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(FileLogger.LogsDirectory);
        Process.Start(new ProcessStartInfo
        {
            FileName = FileLogger.LogsDirectory,
            UseShellExecute = true
        });
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(ConnectTimeoutBox.Text.Trim(), out int connSec)) connSec = 6;
        if (!int.TryParse(HeartbeatTimeoutBox.Text.Trim(), out int hbSec)) hbSec = 6;

        _config.LaunchOnWindowsStartup = LaunchStartupCheck.IsChecked == true;
        _config.StartMinimized = StartMinimizedCheck.IsChecked == true;
        _config.MinimizeToTrayOnClose = MinimizeToTrayCheck.IsChecked == true;
        _config.PreferredAutoConnect = (AutoConnectMode)Math.Clamp(AutoConnectCombo.SelectedIndex, 0, 2);
        _config.AutoReconnectWifi = AutoReconnectCheck.IsChecked == true;
        _config.ConnectionTimeoutSeconds = Math.Clamp(connSec, 2, 30);
        _config.HeartbeatTimeoutSeconds = Math.Clamp(hbSec, 3, 30);
        _config.EmergencyHotkey = (EmergencyHotkeyPreset)Math.Clamp(EmergencyHotkeyCombo.SelectedIndex, 0, 2);
        _config.MouseSensitivityMultiplier = Math.Round(SensitivitySlider.Value, 2);
        _config.EnableClipboardSync = ClipboardSyncCheck.IsChecked == true;
        _config.LogLevel = (AppLogLevel)Math.Clamp(LogLevelCombo.SelectedIndex, 0, 3);

        Saved = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Saved = false;
        Close();
    }
}
