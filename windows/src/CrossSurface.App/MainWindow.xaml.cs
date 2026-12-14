using System.ComponentModel;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CrossSurface.Core.Layout;
using CrossSurface.Core.Settings;
using CrossSurface.Core.StateMachine;
using CrossSurface.Transport;
using WinForms = System.Windows.Forms;

namespace CrossSurface.App;

public partial class MainWindow : Window
{
    private readonly CrossSurfaceCoordinator _coordinator = new();
    private readonly HashSet<string> _discoveredHosts = new(StringComparer.OrdinalIgnoreCase);
    private WinForms.NotifyIcon? _trayIcon;
    private bool _initializingUi = true;
    private bool _forceExit;
    private int? _lastLatencyMs;

    public MainWindow()
    {
        InitializeComponent();

        _coordinator.StateUpdated += OnCoordinatorStateUpdated;
        _coordinator.AndroidDisplayUpdated += OnAndroidDisplayUpdated;
        _coordinator.LanDeviceDiscovered += OnLanDeviceDiscovered;
        _coordinator.LatencyUpdated += OnLatencyUpdated;
        _coordinator.EventCountUpdated += OnEventCountUpdated;
        _coordinator.LogMessage += AppendLog;

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        SyncUiFromConfig();
        InitTrayIcon();

        try
        {
            _coordinator.StartCaptureEngine();
        }
        catch (Exception ex)
        {
            AppendLog($"Failed to start Win32 input capture: {ex.Message}");
            System.Windows.MessageBox.Show(this, ex.Message, "CrossSurface Hook Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        bool startMin = _coordinator.Config.StartMinimized ||
                        Environment.GetCommandLineArgs().Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (startMin)
        {
            WindowState = WindowState.Minimized;
            if (_coordinator.Config.MinimizeToTrayOnClose)
            {
                Hide();
            }
        }
    }

    private void SyncUiFromConfig()
    {
        _initializingUi = true;
        ModeCombo.SelectedIndex = _coordinator.Config.ActiveMode == OperatingMode.PhysicalOverlay ? 0 : 1;
        AutoBoundaryCheck.IsChecked = _coordinator.Config.EnableBoundarySwitching;
        ClipboardSyncCheck.IsChecked = _coordinator.Config.EnableClipboardSync;
        AutoReconnectCheck.IsChecked = _coordinator.Config.AutoReconnectWifi;

        WifiHostCombo.Text = _coordinator.Config.WifiHost;
        WifiPortBox.Text = _coordinator.Config.WifiPort.ToString();
        WifiPinBox.Text = _coordinator.Config.WifiPairingPin;
        if (!string.IsNullOrWhiteSpace(_coordinator.Config.WifiHost))
        {
            AddDiscoveredHostIfNew(_coordinator.Config.WifiHost);
        }

        string emergencyLabel = _coordinator.Config.EmergencyHotkey switch
        {
            EmergencyHotkeyPreset.CtrlAltPause => "Ctrl+Alt+Pause",
            EmergencyHotkeyPreset.CtrlShiftF12 => "Ctrl+Shift+F12",
            _ => "Ctrl+Alt+Shift+Esc"
        };
        HotkeyHintText.Text = $"Hotkeys:  Ctrl+Alt+Shift+A (Manual Toggle)   |   {emergencyLabel} (Emergency Release)";

        UpdateRegionSummary();
        _initializingUi = false;
    }

    private void InitTrayIcon()
    {
        if (_trayIcon != null) return;
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Open CrossSurface", null, (_, _) => Dispatcher.Invoke(RestoreFromTray));
        menu.Items.Add("Emergency Release", null, (_, _) => _coordinator.EmergencyRelease());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Dispatcher.Invoke(() =>
        {
            _forceExit = true;
            Close();
        }));

        _trayIcon = new WinForms.NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "CrossSurface",
            Visible = true,
            ContextMenuStrip = menu
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_forceExit && _coordinator.Config.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        await _coordinator.DisposeAsync();
    }

    private async void OnConnectUsbClick(object sender, RoutedEventArgs e)
    {
        SetConnectionButtonsEnabled(false);
        try
        {
            AppendLog("Connecting to Android over USB ADB...");
            await _coordinator.ConnectUsbAsync();
        }
        catch (Exception ex)
        {
            AppendLog($"USB connection error: {ex.Message}");
            System.Windows.MessageBox.Show(this, ex.Message, "USB Connection Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetConnectionButtonsEnabled(true);
        }
    }

    private async void OnConnectWifiClick(object sender, RoutedEventArgs e)
    {
        string host = WifiHostCombo.Text.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            System.Windows.MessageBox.Show(this, "Enter the phone's Wi-Fi IP address or wait for auto-discovery.", "Wi-Fi Target Missing", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!int.TryParse(WifiPortBox.Text.Trim(), out int port) || port <= 0 || port > 65535)
        {
            System.Windows.MessageBox.Show(this, "Enter a valid TCP port (1–65535).", "Invalid Port", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string pin = WifiPinBox.Text.Trim();
        if (string.IsNullOrEmpty(pin))
        {
            System.Windows.MessageBox.Show(this, "Enter the Pairing PIN shown on the phone.", "Missing Pairing PIN", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SetConnectionButtonsEnabled(false);
        try
        {
            AppendLog($"Connecting over encrypted Wi-Fi to {host}:{port}...");
            await _coordinator.ConnectWifiAsync(host, port, pin);
        }
        catch (Exception ex)
        {
            AppendLog($"Wi-Fi connection error: {ex.Message}");
            System.Windows.MessageBox.Show(this, ex.Message, "Wi-Fi Connection Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetConnectionButtonsEnabled(true);
        }
    }

    private async void OnStartWifiAgentClick(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(WifiPortBox.Text.Trim(), out int port) || port <= 0 || port > 65535) port = 27190;
        string pin = string.IsNullOrWhiteSpace(WifiPinBox.Text) ? "482910" : WifiPinBox.Text.Trim();

        SetConnectionButtonsEnabled(false);
        try
        {
            AppendLog("Starting detached Wi-Fi agent on Android via USB...");
            string? ip = await _coordinator.StartDetachedWifiAgentViaUsbAsync(pin, port);
            if (!string.IsNullOrEmpty(ip))
            {
                AddDiscoveredHostIfNew(ip);
                WifiHostCombo.Text = ip;
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Failed to start Wi-Fi agent via USB: {ex.Message}");
            System.Windows.MessageBox.Show(this, ex.Message, "Wi-Fi Agent Setup Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetConnectionButtonsEnabled(true);
        }
    }

    private async void OnDisconnectClick(object sender, RoutedEventArgs e)
    {
        SetConnectionButtonsEnabled(false);
        try
        {
            await _coordinator.DisconnectAsync();
        }
        finally
        {
            SetConnectionButtonsEnabled(true);
        }
    }

    private void SetConnectionButtonsEnabled(bool enabled)
    {
        ConnectUsbButton.IsEnabled = enabled;
        ConnectWifiButton.IsEnabled = enabled;
        StartWifiAgentButton.IsEnabled = enabled;
    }

    private void OnConfigureLayoutClick(object sender, RoutedEventArgs e)
    {
        var editor = new LayoutEditorWindow(_coordinator.Config, _coordinator.AndroidDisplay)
        {
            Owner = this
        };

        editor.ShowDialog();
        if (editor.Saved)
        {
            _coordinator.UpdateLayouts(editor.ResultRect, editor.ResultPointerGain, editor.ResultSideConfig, save: true);
            UpdateRegionSummary();
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        var settings = new SettingsWindow(_coordinator.Config)
        {
            Owner = this
        };

        settings.ShowDialog();
        if (settings.Saved)
        {
            _coordinator.ApplyAndSaveSettings();
            SyncUiFromConfig();
        }
    }

    private void OnModeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingUi) return;
        ApplyPreferences();
    }

    private void OnPreferenceChanged(object sender, RoutedEventArgs e)
    {
        if (_initializingUi) return;
        ApplyPreferences();
    }

    private void ApplyPreferences()
    {
        var mode = ModeCombo.SelectedIndex == 0 ? OperatingMode.PhysicalOverlay : OperatingMode.SideBySide;
        bool boundary = AutoBoundaryCheck.IsChecked == true;
        bool clipboard = ClipboardSyncCheck.IsChecked == true;
        bool autoReconnect = AutoReconnectCheck.IsChecked == true;
        _coordinator.SetPreferences(mode, boundary, clipboard, autoReconnect);
        UpdateRegionSummary();
    }

    private void UpdateRegionSummary()
    {
        if (_coordinator.Config.ActiveMode == OperatingMode.SideBySide)
        {
            RegionInfoText.Text = $"{_coordinator.Config.SideEdge} Edge ({(int)Math.Round(_coordinator.Config.SideEdgeSpanRatio * 100)}% span, {_coordinator.Config.SideSensitivityScale:0.00}x)";
        }
        else
        {
            var r = _coordinator.Config.OverlayRegion;
            RegionInfoText.Text = $"({r.X},{r.Y}) {r.Width}x{r.Height} ({_coordinator.Config.OverlayPointerGain:0.00}x)";
        }
    }

    private void OnToggleClick(object sender, RoutedEventArgs e) => _coordinator.ToggleControl();

    private void OnEmergencyClick(object sender, RoutedEventArgs e) => _coordinator.EmergencyRelease();

    private void OnLanDeviceDiscovered(DiscoveredAndroidDevice device)
    {
        Dispatcher.BeginInvoke(() =>
        {
            bool added = AddDiscoveredHostIfNew(device.IpAddress);
            if (added)
            {
                AppendLog($"Discovered on Wi-Fi: {device.DeviceName} at {device.IpAddress}:{device.Port} ({device.WidthPx}x{device.HeightPx})");
            }
            if (string.IsNullOrWhiteSpace(WifiHostCombo.Text))
            {
                WifiHostCombo.Text = device.IpAddress;
                WifiPortBox.Text = device.Port.ToString();
            }
        });
    }

    private bool AddDiscoveredHostIfNew(string ip)
    {
        if (string.IsNullOrWhiteSpace(ip) || !_discoveredHosts.Add(ip)) return false;
        WifiHostCombo.Items.Add(ip);
        return true;
    }

    private void OnLatencyUpdated(int ms)
    {
        _lastLatencyMs = ms;
        Dispatcher.BeginInvoke(RefreshTransportBanner);
    }

    private void OnCoordinatorStateUpdated(OwnershipState state, string reason)
    {
        Dispatcher.BeginInvoke(() =>
        {
            StatusText.Text = state.ToString().ToUpperInvariant();
            StatusPill.Background = state switch
            {
                OwnershipState.AndroidActive => new SolidColorBrush(System.Windows.Media.Color.FromRgb(16, 185, 129)),
                OwnershipState.WindowsActive => new SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 99, 235)),
                OwnershipState.ErrorRecovery => new SolidColorBrush(System.Windows.Media.Color.FromRgb(220, 38, 38)),
                _ => new SolidColorBrush(System.Windows.Media.Color.FromRgb(51, 65, 85))
            };

            bool connected = state != OwnershipState.Disconnected;
            DisconnectButton.IsEnabled = connected;
            ToggleButton.IsEnabled = connected;
            if (!connected) _lastLatencyMs = null;
            RefreshTransportBanner();
        });
    }

    private void RefreshTransportBanner()
    {
        string summary = _coordinator.TransportSummary;
        TransportInfoText.Text = _lastLatencyMs.HasValue
            ? $"{summary} • {_lastLatencyMs.Value} ms"
            : summary;
    }

    private void OnAndroidDisplayUpdated(AndroidDisplayInfo info)
    {
        Dispatcher.BeginInvoke(() =>
        {
            DisplayInfoText.Text = $"{info.WidthPx}x{info.HeightPx} ({info.DensityDpi} dpi, {info.Rotation})";
        });
    }

    private void OnEventCountUpdated(long count)
    {
        Dispatcher.BeginInvoke(() => EventCountText.Text = count.ToString());
    }

    private void AppendLog(string message)
    {
        Dispatcher.BeginInvoke(() =>
        {
            string line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
            LogBox.AppendText(line + Environment.NewLine);
            LogBox.ScrollToEnd();
        });
    }
}
