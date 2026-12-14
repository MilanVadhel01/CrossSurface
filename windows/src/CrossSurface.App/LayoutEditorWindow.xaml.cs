using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CrossSurface.Core.Layout;
using CrossSurface.Core.Settings;
using CrossSurface.Win32;

namespace CrossSurface.App;

public partial class LayoutEditorWindow : Window
{
    private readonly IReadOnlyList<DisplayMonitorInfo> _monitors;
    private readonly AndroidDisplayInfo? _androidDisplay;
    private PhysicalRect _virtualBounds;
    private PhysicalRect _phoneRect;
    private double _pointerGain;

    private SideEdge _sideEdge;
    private string _sideMonitorDevice;
    private double _sideOffsetRatio;
    private double _sideSpanRatio;
    private double _sideSensitivity;

    private double _scale = 0.25;
    private double _offsetX;
    private double _offsetY;
    private bool _suppressUiEvents = true;

    private Border? _phoneVisual;
    private OverlayGuideWindow? _guideWindow;

    public PhysicalRect ResultRect => _phoneRect;
    public double ResultPointerGain => _pointerGain;
    public SideBySideLayoutConfig ResultSideConfig =>
        new(_sideMonitorDevice, _sideEdge, _sideOffsetRatio, _sideSpanRatio, _sideSensitivity);
    public bool Saved { get; private set; }

    public LayoutEditorWindow(CrossSurfaceConfig config, AndroidDisplayInfo? androidDisplay)
    {
        InitializeComponent();
        _monitors = DpiMonitorEnumerator.GetMonitors();
        _androidDisplay = androidDisplay;
        _phoneRect = config.OverlayRegion;
        _pointerGain = Math.Clamp(config.OverlayPointerGain, 0.3, 2.5);

        _sideEdge = config.SideEdge;
        _sideMonitorDevice = config.SideTargetMonitor;
        _sideOffsetRatio = Math.Clamp(config.SideAlignmentOffsetRatio, 0.0, 0.85);
        _sideSpanRatio = Math.Clamp(config.SideEdgeSpanRatio, 0.15, 1.0);
        _sideSensitivity = Math.Clamp(config.SideSensitivityScale, 0.4, 2.5);

        ComputeVirtualBounds();

        Loaded += (_, _) =>
        {
            _suppressUiEvents = true;

            ModeTabs.SelectedIndex = config.ActiveMode == OperatingMode.SideBySide ? 1 : 0;

            GainSlider.Value = _pointerGain;
            GainValueText.Text = $"{_pointerGain:0.00}x";
            UpdateNumericBoxes();

            if (_androidDisplay != null)
            {
                PhoneMetaText.Text = $"Phone Display: {_androidDisplay.WidthPx}x{_androidDisplay.HeightPx} ({_androidDisplay.DensityDpi} dpi, {_androidDisplay.Rotation})";
            }

            PopulateMonitorsCombo();
            SetEdgeRadio(_sideEdge);
            SideOffsetSlider.Value = _sideOffsetRatio;
            SideSpanSlider.Value = _sideSpanRatio;
            SideSensSlider.Value = _sideSensitivity;
            UpdateSideValueLabels();

            _suppressUiEvents = false;

            RenderCanvas();
            RenderSidePreview();
        };

        Closing += (_, _) =>
        {
            _guideWindow?.Close();
            _guideWindow = null;
        };
    }

    private void PopulateMonitorsCombo()
    {
        MonitorCombo.Items.Clear();
        int selectedIdx = 0;
        for (int i = 0; i < _monitors.Count; i++)
        {
            var m = _monitors[i];
            MonitorCombo.Items.Add(new ComboBoxItem
            {
                Content = $"{(m.IsPrimary ? "Primary" : $"Monitor {i + 1}")} ({m.Bounds.Width}x{m.Bounds.Height})",
                Tag = m.DeviceName
            });
            if (string.Equals(m.DeviceName, _sideMonitorDevice, StringComparison.OrdinalIgnoreCase) ||
                (string.IsNullOrEmpty(_sideMonitorDevice) && m.IsPrimary))
            {
                selectedIdx = i;
                _sideMonitorDevice = m.DeviceName;
            }
        }
        if (MonitorCombo.Items.Count > 0)
        {
            MonitorCombo.SelectedIndex = selectedIdx;
        }
    }

    private void SetEdgeRadio(SideEdge edge)
    {
        EdgeLeftRadio.IsChecked = edge == SideEdge.Left;
        EdgeRightRadio.IsChecked = edge == SideEdge.Right;
        EdgeTopRadio.IsChecked = edge == SideEdge.Top;
        EdgeBottomRadio.IsChecked = edge == SideEdge.Bottom;
    }

    private void ComputeVirtualBounds()
    {
        if (_monitors.Count == 0)
        {
            _virtualBounds = new PhysicalRect(0, 0, 1920, 1080);
            return;
        }

        int minX = _monitors.Min(m => m.Bounds.X);
        int minY = _monitors.Min(m => m.Bounds.Y);
        int maxX = _monitors.Max(m => m.Bounds.Right);
        int maxY = _monitors.Max(m => m.Bounds.Bottom);
        _virtualBounds = new PhysicalRect(minX, minY, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY));
    }

    private void OnCanvasSizeChanged(object sender, SizeChangedEventArgs e) => RenderCanvas();
    private void OnSideCanvasSizeChanged(object sender, SizeChangedEventArgs e) => RenderSidePreview();

    private void RenderCanvas()
    {
        if (DisplayCanvas.ActualWidth <= 20 || DisplayCanvas.ActualHeight <= 20) return;

        DisplayCanvas.Children.Clear();

        double pad = 24.0;
        double availW = DisplayCanvas.ActualWidth - pad * 2;
        double availH = DisplayCanvas.ActualHeight - pad * 2;

        _scale = Math.Min(availW / _virtualBounds.Width, availH / _virtualBounds.Height);
        double drawnW = _virtualBounds.Width * _scale;
        double drawnH = _virtualBounds.Height * _scale;
        _offsetX = (DisplayCanvas.ActualWidth - drawnW) / 2.0;
        _offsetY = (DisplayCanvas.ActualHeight - drawnH) / 2.0;

        foreach (var mon in _monitors)
        {
            double mx = _offsetX + (mon.Bounds.X - _virtualBounds.X) * _scale;
            double my = _offsetY + (mon.Bounds.Y - _virtualBounds.Y) * _scale;
            double mw = mon.Bounds.Width * _scale;
            double mh = mon.Bounds.Height * _scale;

            var monBorder = new Border
            {
                Width = mw,
                Height = mh,
                Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
                BorderBrush = new SolidColorBrush(mon.IsPrimary ? Color.FromRgb(59, 130, 246) : Color.FromRgb(71, 85, 105)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(4),
                Child = new TextBlock
                {
                    Text = $"{(mon.IsPrimary ? "Primary" : "Monitor")} {mon.Bounds.Width}x{mon.Bounds.Height}",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 11,
                    Margin = new Thickness(8, 6, 0, 0)
                }
            };
            Canvas.SetLeft(monBorder, mx);
            Canvas.SetTop(monBorder, my);
            DisplayCanvas.Children.Add(monBorder);
        }

        BuildPhoneVisual();
        PositionPhoneVisual();
        SyncGuideWindow();
    }

    private void RenderSidePreview()
    {
        double cw = SidePreviewCanvas.ActualWidth;
        double ch = SidePreviewCanvas.ActualHeight;
        if (cw <= 40 || ch <= 40) return;

        SidePreviewCanvas.Children.Clear();

        double laptopW = cw * 0.44;
        double laptopH = laptopW * (9.0 / 16.0);
        if (laptopH > ch * 0.48)
        {
            laptopH = ch * 0.48;
            laptopW = laptopH * (16.0 / 9.0);
        }

        double lx = (cw - laptopW) / 2.0;
        double ly = (ch - laptopH) / 2.0;

        var laptop = new Border
        {
            Width = laptopW,
            Height = laptopH,
            Background = new SolidColorBrush(Color.FromRgb(15, 23, 42)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(59, 130, 246)),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            Child = new TextBlock
            {
                Text = "LAPTOP",
                Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184)),
                FontWeight = FontWeights.Bold,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Canvas.SetLeft(laptop, lx);
        Canvas.SetTop(laptop, ly);
        SidePreviewCanvas.Children.Add(laptop);

        double effectiveSpan = Math.Clamp(_sideSpanRatio, 0.15, 1.0 - _sideOffsetRatio);
        double phoneW, phoneH, px, py, barX, barY, barW, barH;
        const double gap = 14.0;

        if (_sideEdge is SideEdge.Left or SideEdge.Right)
        {
            phoneH = Math.Max(46, laptopH * effectiveSpan);
            phoneW = Math.Max(34, phoneH * 0.46);
            py = ly + laptopH * _sideOffsetRatio;
            px = _sideEdge == SideEdge.Left ? lx - gap - phoneW : lx + laptopW + gap;

            barW = 4;
            barH = phoneH;
            barX = _sideEdge == SideEdge.Left ? lx - 2 : lx + laptopW - 2;
            barY = py;
        }
        else
        {
            phoneW = Math.Max(64, laptopW * effectiveSpan);
            phoneH = Math.Max(38, phoneW * 0.45);
            px = lx + laptopW * _sideOffsetRatio;
            py = _sideEdge == SideEdge.Top ? ly - gap - phoneH : ly + laptopH + gap;

            barW = phoneW;
            barH = 4;
            barX = px;
            barY = _sideEdge == SideEdge.Top ? ly - 2 : ly + laptopH - 2;
        }

        var sharedEdgeBar = new Border
        {
            Width = barW,
            Height = barH,
            Background = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            CornerRadius = new CornerRadius(2)
        };
        Canvas.SetLeft(sharedEdgeBar, barX);
        Canvas.SetTop(sharedEdgeBar, barY);
        SidePreviewCanvas.Children.Add(sharedEdgeBar);

        var phone = new Border
        {
            Width = phoneW,
            Height = phoneH,
            Background = new SolidColorBrush(Color.FromArgb(72, 56, 189, 248)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            Child = new TextBlock
            {
                Text = "PHONE",
                Foreground = new SolidColorBrush(Color.FromRgb(224, 242, 254)),
                FontWeight = FontWeights.Bold,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Canvas.SetLeft(phone, px);
        Canvas.SetTop(phone, py);
        SidePreviewCanvas.Children.Add(phone);
    }

    private void OnSideOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents || !IsLoaded) return;
        if (EdgeLeftRadio.IsChecked == true) _sideEdge = SideEdge.Left;
        else if (EdgeRightRadio.IsChecked == true) _sideEdge = SideEdge.Right;
        else if (EdgeTopRadio.IsChecked == true) _sideEdge = SideEdge.Top;
        else if (EdgeBottomRadio.IsChecked == true) _sideEdge = SideEdge.Bottom;
        RenderSidePreview();
    }

    private void OnSideMonitorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || !IsLoaded) return;
        if (MonitorCombo.SelectedItem is ComboBoxItem item && item.Tag is string dev)
        {
            _sideMonitorDevice = dev;
        }
    }

    private void OnSideSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || !IsLoaded) return;
        _sideOffsetRatio = Math.Round(SideOffsetSlider.Value, 2);
        _sideSpanRatio = Math.Round(Math.Min(SideSpanSlider.Value, 1.0 - _sideOffsetRatio), 2);
        _sideSensitivity = Math.Round(SideSensSlider.Value, 2);
        UpdateSideValueLabels();
        RenderSidePreview();
    }

    private void UpdateSideValueLabels()
    {
        SideOffsetText.Text = $"{(int)Math.Round(_sideOffsetRatio * 100)}%";
        SideSpanText.Text = $"{(int)Math.Round(_sideSpanRatio * 100)}%";
        SideSensText.Text = $"{_sideSensitivity:0.00}x";
    }

    private void BuildPhoneVisual()
    {
        var grid = new Grid();

        var dragThumb = new Thumb
        {
            Background = new SolidColorBrush(Color.FromArgb(64, 56, 189, 248)),
            Cursor = Cursors.SizeAll
        };
        dragThumb.DragDelta += (_, e) =>
        {
            int dx = (int)Math.Round(e.HorizontalChange / _scale);
            int dy = (int)Math.Round(e.VerticalChange / _scale);
            if (dx == 0 && dy == 0) return;

            _phoneRect = ClampToVirtualBounds(_phoneRect with { X = _phoneRect.X + dx, Y = _phoneRect.Y + dy });
            UpdateVisualAndInputs();
        };
        grid.Children.Add(dragThumb);

        var label = new TextBlock
        {
            Text = "PHONE",
            Foreground = new SolidColorBrush(Color.FromRgb(224, 242, 254)),
            FontWeight = FontWeights.Bold,
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        grid.Children.Add(label);

        AddResizeHandle(grid, HorizontalAlignment.Left, VerticalAlignment.Top, Cursors.SizeNWSE, -1, -1);
        AddResizeHandle(grid, HorizontalAlignment.Right, VerticalAlignment.Top, Cursors.SizeNESW, 1, -1);
        AddResizeHandle(grid, HorizontalAlignment.Left, VerticalAlignment.Bottom, Cursors.SizeNESW, -1, 1);
        AddResizeHandle(grid, HorizontalAlignment.Right, VerticalAlignment.Bottom, Cursors.SizeNWSE, 1, 1);

        _phoneVisual = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            Child = grid
        };

        DisplayCanvas.Children.Add(_phoneVisual);
    }

    private void AddResizeHandle(Grid parent, HorizontalAlignment ha, VerticalAlignment va, Cursor cursor, int dirX, int dirY)
    {
        var handle = new Thumb
        {
            Width = 10,
            Height = 10,
            HorizontalAlignment = ha,
            VerticalAlignment = va,
            Margin = new Thickness(-4),
            Background = Brushes.White,
            Cursor = cursor
        };

        handle.DragDelta += (_, e) =>
        {
            int dx = (int)Math.Round(e.HorizontalChange / _scale);
            int dy = (int)Math.Round(e.VerticalChange / _scale);
            if (dx == 0 && dy == 0) return;

            int x = _phoneRect.X;
            int y = _phoneRect.Y;
            int w = _phoneRect.Width;
            int h = _phoneRect.Height;

            const int minSize = 80;
            if (dirX < 0)
            {
                int newW = Math.Max(minSize, w - dx);
                x += w - newW;
                w = newW;
            }
            else if (dirX > 0)
            {
                w = Math.Max(minSize, w + dx);
            }

            if (dirY < 0)
            {
                int newH = Math.Max(minSize, h - dy);
                y += h - newH;
                h = newH;
            }
            else if (dirY > 0)
            {
                h = Math.Max(minSize, h + dy);
            }

            _phoneRect = ClampToVirtualBounds(new PhysicalRect(x, y, w, h));
            UpdateVisualAndInputs();
        };

        parent.Children.Add(handle);
    }

    private void PositionPhoneVisual()
    {
        if (_phoneVisual == null) return;
        double px = _offsetX + (_phoneRect.X - _virtualBounds.X) * _scale;
        double py = _offsetY + (_phoneRect.Y - _virtualBounds.Y) * _scale;
        _phoneVisual.Width = Math.Max(16, _phoneRect.Width * _scale);
        _phoneVisual.Height = Math.Max(16, _phoneRect.Height * _scale);
        Canvas.SetLeft(_phoneVisual, px);
        Canvas.SetTop(_phoneVisual, py);
    }

    private void UpdateVisualAndInputs()
    {
        PositionPhoneVisual();
        SyncGuideWindow();
        _suppressUiEvents = true;
        UpdateNumericBoxes();
        _suppressUiEvents = false;
    }

    private void UpdateNumericBoxes()
    {
        BoxX.Text = _phoneRect.X.ToString();
        BoxY.Text = _phoneRect.Y.ToString();
        BoxW.Text = _phoneRect.Width.ToString();
        BoxH.Text = _phoneRect.Height.ToString();
    }

    private void OnNumericBoxChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents || !IsLoaded) return;
        if (!int.TryParse(BoxX.Text, out int x) ||
            !int.TryParse(BoxY.Text, out int y) ||
            !int.TryParse(BoxW.Text, out int w) ||
            !int.TryParse(BoxH.Text, out int h))
        {
            return;
        }

        if (w < 60 || h < 60) return;
        _phoneRect = ClampToVirtualBounds(new PhysicalRect(x, y, w, h));
        PositionPhoneVisual();
        SyncGuideWindow();
    }

    private void OnResetRectClick(object sender, RoutedEventArgs e)
    {
        var primary = _monitors.FirstOrDefault(m => m.IsPrimary) ?? _monitors.FirstOrDefault();
        int baseX = primary?.Bounds.X ?? 0;
        int baseY = primary?.Bounds.Y ?? 0;
        int w = 320;
        int h = 720;
        if (_androidDisplay is { WidthPx: > 0, HeightPx: > 0 })
        {
            w = (int)Math.Round(h * ((double)_androidDisplay.WidthPx / _androidDisplay.HeightPx));
        }

        _phoneRect = ClampToVirtualBounds(new PhysicalRect(baseX + 120, baseY + 120, w, h));
        UpdateVisualAndInputs();
    }

    private void OnMatchAspectClick(object sender, RoutedEventArgs e)
    {
        double ratio = _androidDisplay is { WidthPx: > 0, HeightPx: > 0 }
            ? (double)_androidDisplay.WidthPx / _androidDisplay.HeightPx
            : 1080.0 / 2436.0;

        int newW = Math.Max(80, (int)Math.Round(_phoneRect.Height * ratio));
        _phoneRect = ClampToVirtualBounds(_phoneRect with { Width = newW });
        UpdateVisualAndInputs();
    }

    private void OnGainChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents || !IsLoaded) return;
        _pointerGain = Math.Round(e.NewValue, 2);
        GainValueText.Text = $"{_pointerGain:0.00}x";
    }

    private void OnGuideToggled(object sender, RoutedEventArgs e)
    {
        if (GuideToggle.IsChecked == true)
        {
            _guideWindow ??= new OverlayGuideWindow();
            _guideWindow.UpdateBounds(_phoneRect);
            _guideWindow.Show();
        }
        else
        {
            _guideWindow?.Close();
            _guideWindow = null;
        }
    }

    private void SyncGuideWindow() => _guideWindow?.UpdateBounds(_phoneRect);

    private PhysicalRect ClampToVirtualBounds(PhysicalRect rect)
    {
        int w = Math.Clamp(rect.Width, 60, _virtualBounds.Width);
        int h = Math.Clamp(rect.Height, 60, _virtualBounds.Height);
        int x = Math.Clamp(rect.X, _virtualBounds.X, _virtualBounds.Right - w);
        int y = Math.Clamp(rect.Y, _virtualBounds.Y, _virtualBounds.Bottom - h);
        return new PhysicalRect(x, y, w, h);
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        Saved = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        Saved = false;
        Close();
    }
}
