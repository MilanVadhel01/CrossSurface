using CrossSurface.App.Config;
using CrossSurface.App.Diagnostics;
using CrossSurface.Core.Input;
using CrossSurface.Core.Layout;
using CrossSurface.Core.Protocol;
using CrossSurface.Core.Settings;
using CrossSurface.Core.StateMachine;
using CrossSurface.Transport;
using CrossSurface.Win32;

namespace CrossSurface.App;

/// <summary>
/// Coordinates Win32 input capture, spatial boundary trackers (Overlay & Side-by-Side),
/// OwnershipStateMachine, clipboard sync, LAN discovery, logging, and USB/Wi-Fi transports.
/// </summary>
public sealed class CrossSurfaceCoordinator : IAsyncDisposable
{
    private readonly OwnershipStateMachine _stateMachine = new();
    private readonly WindowsInputCaptureEngine _captureEngine = new();
    private readonly ClipboardWatcherService _clipboardWatcher = new();
    private readonly LanDiscoveryService _discovery = new();
    private readonly FileLogger _logger = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly OverlayBoundaryTracker _overlayTracker;
    private readonly SideBySideBoundaryTracker _sideTracker;
    private readonly CrossSurfaceConfig _config;

    private ITransportClient? _transport;
    private CancellationTokenSource? _reconnectCts;
    private Task? _routingTask;
    private HidModifierMask _activeAndroidModifiers = HidModifierMask.None;
    private OperatingMode? _activeSpatialMode;
    private double _gainRemainderX;
    private double _gainRemainderY;
    private uint _seq;
    private long _routedEventCount;
    private bool _userInitiatedDisconnect;

    public OwnershipState CurrentState => _stateMachine.CurrentState;
    public AndroidDisplayInfo? AndroidDisplay => _transport?.DeviceDisplay;
    public CrossSurfaceConfig Config => _config;
    public string TransportSummary => _transport?.TransportSummary ?? "Disconnected";
    public long RoutedEventCount => Interlocked.Read(ref _routedEventCount);

    public event Action<OwnershipState, string>? StateUpdated;
    public event Action<AndroidDisplayInfo>? AndroidDisplayUpdated;
    public event Action<DiscoveredAndroidDevice>? LanDeviceDiscovered;
    public event Action<int>? LatencyUpdated;
    public event Action<string>? LogMessage;
    public event Action<long>? EventCountUpdated;

    public CrossSurfaceCoordinator()
    {
        _config = SettingsStore.Load();
        ApplyRuntimeSettings();

        _overlayTracker = new OverlayBoundaryTracker(_config.OverlayRegion, exitCooldownMs: 140);
        _sideTracker = new SideBySideBoundaryTracker(
            ResolveTargetMonitorBounds(),
            BuildSideConfig(),
            exitCooldownMs: 180);

        _stateMachine.StateChanged += OnStateChanged;
        _captureEngine.CheckSpatialEntry = HandleSpatialEntryCheck;
        _captureEngine.EmergencyReleaseRequested += OnEmergencyRelease;
        _captureEngine.ToggleCaptureRequested += OnToggleRequested;
        _captureEngine.DiagnosticLog += msg => EmitLog(AppLogLevel.Debug, msg);

        _clipboardWatcher.LocalClipboardTextChanged += OnLocalClipboardChanged;
        _clipboardWatcher.DiagnosticLog += msg => EmitLog(AppLogLevel.Warn, msg);
        _discovery.DeviceDiscovered += dev => LanDeviceDiscovered?.Invoke(dev);
    }

    public void StartCaptureEngine()
    {
        _captureEngine.Start();
        _clipboardWatcher.Start();
        _discovery.Start();
        _routingTask = Task.Run(() => RouteEventsLoopAsync(_cts.Token));
        EmitLog(AppLogLevel.Info, $"Win32 capture, clipboard watcher & LAN discovery started. Mode={_config.ActiveMode}");

        if (_config.PreferredAutoConnect == AutoConnectMode.Usb)
        {
            _ = Task.Run(async () =>
            {
                try { await ConnectUsbAsync(_cts.Token); }
                catch (Exception ex) { EmitLog(AppLogLevel.Warn, $"Auto-connect USB skipped: {ex.Message}"); }
            });
        }
        else if (_config.PreferredAutoConnect == AutoConnectMode.Wifi && !string.IsNullOrWhiteSpace(_config.WifiHost))
        {
            _ = Task.Run(async () =>
            {
                try { await ConnectWifiAsync(_config.WifiHost, _config.WifiPort, _config.WifiPairingPin, _cts.Token); }
                catch (Exception ex) { EmitLog(AppLogLevel.Warn, $"Auto-connect Wi-Fi failed: {ex.Message}"); }
            });
        }
    }

    public void ApplyAndSaveSettings()
    {
        ApplyRuntimeSettings();
        SettingsStore.Save(_config);
        StartupManager.ApplyStartupPreference(_config.LaunchOnWindowsStartup, _config.StartMinimized);
        EmitLog(AppLogLevel.Info, $"Settings saved. EmergencyHotkey={_config.EmergencyHotkey}, Sens={_config.MouseSensitivityMultiplier:0.00}x, Log={_config.LogLevel}");
    }

    private void ApplyRuntimeSettings()
    {
        _logger.MinimumLevel = _config.LogLevel;
        _captureEngine.EmergencyHotkey = _config.EmergencyHotkey;
    }

    public void UpdateLayouts(PhysicalRect overlayRect, double overlayGain, SideBySideLayoutConfig sideConfig, bool save = true)
    {
        _config.OverlayRegion = overlayRect;
        _config.OverlayPointerGain = Math.Clamp(overlayGain, 0.3, 2.5);
        _config.SideTargetMonitor = sideConfig.TargetMonitorDeviceName;
        _config.SideEdge = sideConfig.Edge;
        _config.SideAlignmentOffsetRatio = sideConfig.AlignmentOffsetRatio;
        _config.SideEdgeSpanRatio = sideConfig.EdgeSpanRatio;
        _config.SideSensitivityScale = sideConfig.SensitivityScale;

        _overlayTracker.UpdateOverlayRect(overlayRect);
        _sideTracker.UpdateConfiguration(ResolveTargetMonitorBounds(), sideConfig, _transport?.DeviceDisplay);

        if (save) SettingsStore.Save(_config);
        EmitLog(AppLogLevel.Info, $"Layouts saved. Overlay=({overlayRect.X},{overlayRect.Y}) {overlayRect.Width}x{overlayRect.Height}; Side={sideConfig.Edge}");
    }

    public void SetPreferences(OperatingMode mode, bool boundaryEnabled, bool clipboardSyncEnabled, bool autoReconnectWifi)
    {
        _config.ActiveMode = mode;
        _config.EnableBoundarySwitching = boundaryEnabled;
        _config.EnableClipboardSync = clipboardSyncEnabled;
        _config.AutoReconnectWifi = autoReconnectWifi;
        SettingsStore.Save(_config);
    }

    public void SaveWifiTarget(string host, int port, string pin)
    {
        _config.WifiHost = host.Trim();
        _config.WifiPort = port;
        _config.WifiPairingPin = pin.Trim();
        SettingsStore.Save(_config);
    }

    public async Task<string?> StartDetachedWifiAgentViaUsbAsync(string pin, int port, CancellationToken ct = default)
    {
        await DisconnectAsync();
        string? ip = await AdbUsbTransportClient.ProvisionDetachedWifiAgentAsync(pin, port, msg => EmitLog(AppLogLevel.Info, msg), ct);
        if (!string.IsNullOrEmpty(ip))
        {
            SaveWifiTarget(ip, port, pin);
        }
        _discovery.SendProbeNow();
        return ip;
    }

    public async Task ConnectUsbAsync(CancellationToken ct = default)
    {
        CancelReconnectLoop();
        _userInitiatedDisconnect = false;
        await DisposeExistingTransportAsync();

        var usb = new AdbUsbTransportClient();
        AttachTransportEvents(usb, isWifi: false);
        _transport = usb;
        await usb.ConnectAsync(ct);
        _stateMachine.OnConnected();
    }

    public async Task ConnectWifiAsync(string host, int port, string pin, CancellationToken ct = default)
    {
        CancelReconnectLoop();
        _userInitiatedDisconnect = false;
        SaveWifiTarget(host, port, pin);
        await DisposeExistingTransportAsync();

        var wifi = new WifiTransportClient(host, port, pin, _config.ConnectionTimeoutSeconds, _config.HeartbeatTimeoutSeconds);
        AttachTransportEvents(wifi, isWifi: true);
        _transport = wifi;
        await wifi.ConnectAsync(ct);
        _stateMachine.OnConnected();
    }

    public async Task DisconnectAsync()
    {
        _userInitiatedDisconnect = true;
        CancelReconnectLoop();
        _activeSpatialMode = null;
        _activeAndroidModifiers = HidModifierMask.None;
        _captureEngine.ExitAndroidControl();
        _stateMachine.OnDisconnected("User disconnected");
        await DisposeExistingTransportAsync();
    }

    private void AttachTransportEvents(ITransportClient client, bool isWifi)
    {
        client.DiagnosticLog += msg => EmitLog(AppLogLevel.Info, msg);
        client.DeviceDisplayUpdated += info =>
        {
            _sideTracker.UpdateConfiguration(ResolveTargetMonitorBounds(), BuildSideConfig(), info);
            AndroidDisplayUpdated?.Invoke(info);
        };
        client.ClipboardTextReceived += OnRemoteClipboardReceived;
        client.LatencyUpdated += ms => LatencyUpdated?.Invoke(ms);
        client.Disconnected += reason =>
        {
            _activeSpatialMode = null;
            _activeAndroidModifiers = HidModifierMask.None;
            _captureEngine.ExitAndroidControl();
            _stateMachine.OnDisconnected(reason);

            if (isWifi && !_userInitiatedDisconnect && _config.AutoReconnectWifi)
            {
                StartWifiReconnectLoop();
            }
        };
    }

    private void StartWifiReconnectLoop()
    {
        CancelReconnectLoop();
        _reconnectCts = new CancellationTokenSource();
        CancellationToken ct = _reconnectCts.Token;

        _ = Task.Run(async () =>
        {
            int[] delaysSec = [1, 2, 4, 8, 10];
            int attempt = 0;

            while (!ct.IsCancellationRequested && !_userInitiatedDisconnect && _config.AutoReconnectWifi)
            {
                int waitSec = delaysSec[Math.Min(attempt, delaysSec.Length - 1)];
                attempt++;
                EmitLog(AppLogLevel.Info, $"Wi-Fi auto-reconnect attempt #{attempt} in {waitSec}s...");

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(waitSec), ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) break;

                    await DisposeExistingTransportAsync().ConfigureAwait(false);
                    var wifi = new WifiTransportClient(
                        _config.WifiHost,
                        _config.WifiPort,
                        _config.WifiPairingPin,
                        _config.ConnectionTimeoutSeconds,
                        _config.HeartbeatTimeoutSeconds);
                    AttachTransportEvents(wifi, isWifi: true);
                    _transport = wifi;
                    await wifi.ConnectAsync(ct).ConfigureAwait(false);
                    _stateMachine.OnConnected();
                    EmitLog(AppLogLevel.Info, "Wi-Fi auto-reconnect succeeded.");
                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    EmitLog(AppLogLevel.Warn, $"Reconnect failed: {ex.Message}");
                }
            }
        }, ct);
    }

    private void CancelReconnectLoop()
    {
        try { _reconnectCts?.Cancel(); } catch { }
        _reconnectCts?.Dispose();
        _reconnectCts = null;
    }

    private async Task DisposeExistingTransportAsync()
    {
        if (_transport != null)
        {
            await _transport.DisposeAsync().ConfigureAwait(false);
            _transport = null;
        }
    }

    public void ToggleControl()
    {
        if (_stateMachine.CurrentState == OwnershipState.WindowsActive)
        {
            EnterAndroidManual();
        }
        else if (_stateMachine.IsAndroidControlling)
        {
            ExitToWindows("Manual toggle back to Windows", overrideRestore: null);
        }
        else
        {
            EmitLog(AppLogLevel.Warn, "Connect an Android device first before switching control.");
        }
    }

    public void EmergencyRelease() => OnEmergencyRelease();

    private void OnLocalClipboardChanged(string text)
    {
        if (!_config.EnableClipboardSync || _transport is not { IsConnected: true }) return;
        byte[] frame = ProtocolCodec.EncodeClipboardText(NextSequence(), text);
        _ = _transport.EnqueueFrameAsync(frame);
        EmitLog(AppLogLevel.Debug, $"Clipboard -> Android ({text.Length} chars)");
    }

    private void OnRemoteClipboardReceived(string text)
    {
        if (!_config.EnableClipboardSync) return;
        if (_clipboardWatcher.TryApplyRemoteText(text))
        {
            EmitLog(AppLogLevel.Debug, $"Clipboard <- Android ({text.Length} chars)");
        }
    }

    private bool HandleSpatialEntryCheck(PhysicalPoint pt)
    {
        if (!_config.EnableBoundarySwitching ||
            _stateMachine.CurrentState != OwnershipState.WindowsActive ||
            _transport is not { IsConnected: true })
        {
            return false;
        }

        long now = DateTime.UtcNow.Ticks;

        if (_config.ActiveMode == OperatingMode.PhysicalOverlay)
        {
            OverlayEntryDecision decision = _overlayTracker.CheckWindowsPointerEntry(pt, now);
            if (!decision.ShouldEnter) return false;

            var tr = _stateMachine.SwitchToAndroid($"Entered phone overlay at ({pt.X},{pt.Y})");
            if (!tr.Changed) return false;

            HidModifierMask heldMods = _captureEngine.CaptureAndReleaseHeldWindowsModifiers();
            _activeSpatialMode = OperatingMode.PhysicalOverlay;
            _activeAndroidModifiers = heldMods;
            _gainRemainderX = 0;
            _gainRemainderY = 0;

            _captureEngine.EnterAndroidControl(pt);
            _ = _transport.EnqueueFrameAsync(
                ProtocolCodec.EncodeOwnershipChanged(NextSequence(), OwnershipTarget.Android, modeFlag: 1, decision.NormX16, decision.NormY16, heldMods));
            return true;
        }

        if (_config.ActiveMode == OperatingMode.SideBySide)
        {
            SideEntryDecision decision = _sideTracker.CheckWindowsPointerEntry(pt, now);
            if (!decision.ShouldEnter) return false;

            var tr = _stateMachine.SwitchToAndroid($"Crossed {_config.SideEdge} edge at ({pt.X},{pt.Y})");
            if (!tr.Changed) return false;

            HidModifierMask heldMods = _captureEngine.CaptureAndReleaseHeldWindowsModifiers();
            _activeSpatialMode = OperatingMode.SideBySide;
            _activeAndroidModifiers = heldMods;
            _gainRemainderX = 0;
            _gainRemainderY = 0;

            _captureEngine.EnterAndroidControl(pt);
            _ = _transport.EnqueueFrameAsync(
                ProtocolCodec.EncodeOwnershipChanged(NextSequence(), OwnershipTarget.Android, modeFlag: 2, decision.EntryNormX16, decision.EntryNormY16, heldMods));
            return true;
        }

        return false;
    }

    private void EnterAndroidManual()
    {
        var result = _stateMachine.SwitchToAndroid("Manual hotkey / UI toggle");
        if (!result.Changed) return;

        HidModifierMask heldMods = _captureEngine.CaptureAndReleaseHeldWindowsModifiers();
        _activeSpatialMode = null;
        _activeAndroidModifiers = heldMods;
        _gainRemainderX = 0;
        _gainRemainderY = 0;
        _captureEngine.EnterAndroidControl();
        _ = _transport?.EnqueueFrameAsync(ProtocolCodec.EncodeOwnershipChanged(NextSequence(), OwnershipTarget.Android, modeFlag: 0, 0, 0, heldMods));
    }

    private void ExitToWindows(string reason, PhysicalPoint? overrideRestore)
    {
        long now = DateTime.UtcNow.Ticks;
        _activeSpatialMode = null;
        _overlayTracker.MarkExitedNow(now);
        _sideTracker.MarkExitedNow(now);

        _captureEngine.ExitAndroidControl(overrideRestore);
        var result = _stateMachine.SwitchToWindows(reason);
        if (!result.Changed) return;

        _activeAndroidModifiers = HidModifierMask.None;
        _ = _transport?.EnqueueFrameAsync(ProtocolCodec.EncodeReleaseAll(NextSequence()));
        _ = _transport?.EnqueueFrameAsync(ProtocolCodec.EncodeOwnershipChanged(NextSequence(), OwnershipTarget.Windows));
    }

    private void OnToggleRequested() => ToggleControl();

    private void OnEmergencyRelease()
    {
        long now = DateTime.UtcNow.Ticks;
        _activeSpatialMode = null;
        _overlayTracker.MarkExitedNow(now);
        _sideTracker.MarkExitedNow(now);

        _captureEngine.ExitAndroidControl();
        var result = _stateMachine.TriggerEmergencyRelease();
        _activeAndroidModifiers = HidModifierMask.None;
        if (result.Changed)
        {
            _ = _transport?.EnqueueFrameAsync(ProtocolCodec.EncodeReleaseAll(NextSequence()));
            _ = _transport?.EnqueueFrameAsync(ProtocolCodec.EncodeOwnershipChanged(NextSequence(), OwnershipTarget.Windows));
        }
    }

    private void OnStateChanged(TransitionResult tr)
    {
        EmitLog(AppLogLevel.Info, $"State: {tr.PreviousState} -> {tr.CurrentState} ({tr.Reason})");
        StateUpdated?.Invoke(tr.CurrentState, tr.Reason);
    }

    private async Task RouteEventsLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var ev in _captureEngine.Events.ReadAllAsync(ct))
            {
                if (!_stateMachine.IsAndroidControlling || _transport is not { IsConnected: true })
                {
                    continue;
                }

                double globalSens = Math.Clamp(_config.MouseSensitivityMultiplier, 0.4, 2.5);

                switch (ev)
                {
                    case MouseMoveDeltaEvent move:
                    {
                        if (_activeSpatialMode == OperatingMode.PhysicalOverlay)
                        {
                            var step = _overlayTracker.ApplyAndroidDelta(move.DeltaX, move.DeltaY, DateTime.UtcNow.Ticks);
                            if (step.Exited)
                            {
                                ExitToWindows($"Exited phone overlay at ({step.ExitBoundaryPoint.X},{step.ExitBoundaryPoint.Y})", step.ExitBoundaryPoint);
                                break;
                            }

                            (double gainX, double gainY) = ComputeEffectiveOverlayGain();
                            (short sdx, short sdy) = ScaleWithRemainder(move.DeltaX, move.DeltaY, gainX * globalSens, gainY * globalSens);
                            if (sdx != 0 || sdy != 0)
                            {
                                await _transport.EnqueueMouseMoveRelAsync(sdx, sdy, move.TimestampMs);
                                IncrementEventCounter();
                            }
                        }
                        else if (_activeSpatialMode == OperatingMode.SideBySide)
                        {
                            double sens = Math.Clamp(_config.SideSensitivityScale, 0.4, 2.5) * globalSens;
                            var step = _sideTracker.ApplyAndroidDelta(move.DeltaX * sens, move.DeltaY * sens, DateTime.UtcNow.Ticks);
                            if (step.Exited)
                            {
                                ExitToWindows($"Returned from {_config.SideEdge} edge to ({step.ExitWindowsPoint.X},{step.ExitWindowsPoint.Y})", step.ExitWindowsPoint);
                                break;
                            }

                            (short sdx, short sdy) = ScaleWithRemainder(move.DeltaX, move.DeltaY, sens, sens);
                            if (sdx != 0 || sdy != 0)
                            {
                                await _transport.EnqueueMouseMoveRelAsync(sdx, sdy, move.TimestampMs);
                                IncrementEventCounter();
                            }
                        }
                        else
                        {
                            (short sdx, short sdy) = ScaleWithRemainder(move.DeltaX, move.DeltaY, globalSens, globalSens);
                            if (sdx != 0 || sdy != 0)
                            {
                                await _transport.EnqueueMouseMoveRelAsync(sdx, sdy, move.TimestampMs);
                                IncrementEventCounter();
                            }
                        }
                        break;
                    }
                    case MouseButtonEvent btn:
                    {
                        _stateMachine.TrackAndroidButton(btn.Button, btn.Action);
                        byte[] frame = ProtocolCodec.EncodeMouseButton(NextSequence(), btn.Button, btn.Action, btn.TimestampMs);
                        await _transport.EnqueueFrameAsync(frame, ct);
                        IncrementEventCounter();
                        break;
                    }
                    case MouseScrollEvent scroll:
                    {
                        short v = (short)Math.Clamp(scroll.VerticalDelta, short.MinValue, short.MaxValue);
                        short h = (short)Math.Clamp(scroll.HorizontalDelta, short.MinValue, short.MaxValue);
                        byte[] frame = ProtocolCodec.EncodeMouseScroll(NextSequence(), v, h, scroll.TimestampMs);
                        await _transport.EnqueueFrameAsync(frame, ct);
                        IncrementEventCounter();
                        break;
                    }
                    case KeyInputEvent key:
                    {
                        HidModifierMask modBit = HidKeyMapper.GetModifierMaskForVk(key.VirtualKey, key.IsExtended);
                        if (modBit != HidModifierMask.None)
                        {
                            if (key.Action == InputAction.Down) _activeAndroidModifiers |= modBit;
                            else _activeAndroidModifiers &= ~modBit;
                        }

                        if (!HidKeyMapper.TryGetHidUsage(key.VirtualKey, key.IsExtended, out byte hidUsage))
                        {
                            continue;
                        }

                        _stateMachine.TrackAndroidKey(key.VirtualKey, key.Action);
                        byte[] frame = ProtocolCodec.EncodeKeyEvent(
                            NextSequence(),
                            hidUsage,
                            key.VirtualKey,
                            key.Action,
                            _activeAndroidModifiers,
                            key.TimestampMs);
                        await _transport.EnqueueFrameAsync(frame, ct);
                        IncrementEventCounter();
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            EmitLog(AppLogLevel.Error, $"Event router error: {ex.Message}");
        }
    }

    private void EmitLog(AppLogLevel level, string message)
    {
        _logger.Log(level, message);
        if (level >= _config.LogLevel)
        {
            LogMessage?.Invoke(message);
        }
    }

    private SideBySideLayoutConfig BuildSideConfig() =>
        new(_config.SideTargetMonitor, _config.SideEdge, _config.SideAlignmentOffsetRatio, _config.SideEdgeSpanRatio, _config.SideSensitivityScale);

    private PhysicalRect ResolveTargetMonitorBounds()
    {
        var monitors = DpiMonitorEnumerator.GetMonitors();
        var match = monitors.FirstOrDefault(m => string.Equals(m.DeviceName, _config.SideTargetMonitor, StringComparison.OrdinalIgnoreCase))
                    ?? monitors.FirstOrDefault(m => m.IsPrimary)
                    ?? monitors.FirstOrDefault();
        return match?.Bounds ?? new PhysicalRect(0, 0, 1920, 1080);
    }

    private (double GainX, double GainY) ComputeEffectiveOverlayGain()
    {
        var rect = _config.OverlayRegion;
        var android = _transport?.DeviceDisplay;
        if (android == null || rect.Width <= 0 || rect.Height <= 0)
        {
            return (_config.OverlayPointerGain, _config.OverlayPointerGain);
        }

        const double hidDotsPerAndroidPx = 0.55;
        double baseX = (android.WidthPx * hidDotsPerAndroidPx) / rect.Width;
        double baseY = (android.HeightPx * hidDotsPerAndroidPx) / rect.Height;
        return (baseX * _config.OverlayPointerGain, baseY * _config.OverlayPointerGain);
    }

    private (short Dx, short Dy) ScaleWithRemainder(int dx, int dy, double gainX, double gainY)
    {
        double rawX = dx * gainX + _gainRemainderX;
        double rawY = dy * gainY + _gainRemainderY;

        int outX = (int)Math.Truncate(rawX);
        int outY = (int)Math.Truncate(rawY);

        _gainRemainderX = rawX - outX;
        _gainRemainderY = rawY - outY;

        return ((short)Math.Clamp(outX, short.MinValue, short.MaxValue),
                (short)Math.Clamp(outY, short.MinValue, short.MaxValue));
    }

    private void IncrementEventCounter()
    {
        long count = Interlocked.Increment(ref _routedEventCount);
        if ((count & 0x0F) == 1 || count < 20)
        {
            EventCountUpdated?.Invoke(count);
        }
    }

    private uint NextSequence() => Interlocked.Increment(ref _seq);

    public async ValueTask DisposeAsync()
    {
        _userInitiatedDisconnect = true;
        CancelReconnectLoop();
        _captureEngine.ExitAndroidControl();
        _cts.Cancel();
        _discovery.Dispose();
        _captureEngine.Dispose();
        _clipboardWatcher.Dispose();

        if (_routingTask != null)
        {
            await Task.WhenAny(_routingTask, Task.Delay(500));
        }

        await DisposeExistingTransportAsync();
        _logger.Dispose();
        _cts.Dispose();
    }
}
