using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CrossSurface.Core.Layout;
using CrossSurface.Core.StateMachine;

namespace CrossSurface.App;

public partial class MainWindow : Window
{
    private readonly CrossSurfaceCoordinator _coordinator = new();
    private bool _initializingUi = true;

    public MainWindow()
    {
        InitializeComponent();

        _coordinator.StateUpdated += OnCoordinatorStateUpdated;
        _coordinator.AndroidDisplayUpdated += OnAndroidDisplayUpdated;
        _coordinator.EventCountUpdated += OnEventCountUpdated;
        _coordinator.LogMessage += AppendLog;

        Loaded += OnLoaded;
        Closing += OnClosing;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _initializingUi = true;
        ModeCombo.SelectedIndex = _coordinator.Config.ActiveMode == OperatingMode.PhysicalOverlay ? 0 : 1;
        AutoBoundaryCheck.IsChecked = _coordinator.Config.EnableBoundarySwitching;
        ClipboardSyncCheck.IsChecked = _coordinator.Config.EnableClipboardSync;
        UpdateRegionSummary();
        _initializingUi = false;

        try
        {
            _coordinator.StartCaptureEngine();
        }
        catch (Exception ex)
        {
            AppendLog($"Failed to start Win32 input capture: {ex.Message}");
            MessageBox.Show(this, ex.Message, "CrossSurface Hook Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        await _coordinator.DisposeAsync();
    }

    private async void OnConnectClick(object sender, RoutedEventArgs e)
    {
        ConnectButton.IsEnabled = false;
        try
        {
            if (_coordinator.CurrentState == OwnershipState.Disconnected)
            {
                AppendLog("Connecting to Android over USB ADB...");
                await _coordinator.ConnectUsbAsync();
            }
            else
            {
                await _coordinator.DisconnectAsync();
            }
        }
        catch (Exception ex)
        {
            AppendLog($"Connection error: {ex.Message}");
            MessageBox.Show(this, ex.Message, "USB Connection Error", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            ConnectButton.IsEnabled = true;
        }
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

    private void OnModeSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingUi) return;
        ApplyModeSettings();
    }

    private void OnBoundaryCheckChanged(object sender, RoutedEventArgs e)
    {
        if (_initializingUi) return;
        ApplyModeSettings();
    }

    private void ApplyModeSettings()
    {
        var mode = ModeCombo.SelectedIndex == 0 ? OperatingMode.PhysicalOverlay : OperatingMode.SideBySide;
        bool boundary = AutoBoundaryCheck.IsChecked == true;
        bool clipboard = ClipboardSyncCheck.IsChecked == true;
        _coordinator.SetPreferences(mode, boundary, clipboard);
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

    private void OnCoordinatorStateUpdated(OwnershipState state, string reason)
    {
        Dispatcher.BeginInvoke(() =>
        {
            StatusText.Text = state.ToString().ToUpperInvariant();
            StatusPill.Background = state switch
            {
                OwnershipState.AndroidActive => new SolidColorBrush(Color.FromRgb(16, 185, 129)),
                OwnershipState.WindowsActive => new SolidColorBrush(Color.FromRgb(37, 99, 235)),
                OwnershipState.ErrorRecovery => new SolidColorBrush(Color.FromRgb(220, 38, 38)),
                _ => new SolidColorBrush(Color.FromRgb(51, 65, 85))
            };

            bool connected = state != OwnershipState.Disconnected;
            ConnectButton.Content = connected ? "Disconnect" : "Connect USB";
            ToggleButton.IsEnabled = connected;
            TransportInfoText.Text = connected ? "USB ADB (localabstract:crosssurface)" : "USB ADB (Disconnected)";
        });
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
