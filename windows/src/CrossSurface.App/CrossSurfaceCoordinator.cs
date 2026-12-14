using CrossSurface.App.Config;
using CrossSurface.Core.Input;
using CrossSurface.Core.Layout;
using CrossSurface.Core.Protocol;
using CrossSurface.Core.Settings;
using CrossSurface.Core.StateMachine;
using CrossSurface.Transport;
using CrossSurface.Win32;

namespace CrossSurface.App;

/// <summary>
/// Coordinates Win32 input capture, spatial boundary trackers, OwnershipStateMachine, and Android transport.
/// </summary>
public sealed class CrossSurfaceCoordinator : IAsyncDisposable
{
    private readonly OwnershipStateMachine _stateMachine = new();
    private readonly WindowsInputCaptureEngine _captureEngine = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly OverlayBoundaryTracker _overlayTracker;
    private readonly CrossSurfaceConfig _config;

    private ITransportClient? _transport;
    private Task? _routingTask;
    private HidModifierMask _activeAndroidModifiers = HidModifierMask.None;
    private bool _enteredViaSpatialOverlay;
    private double _gainRemainderX;
    private double _gainRemainderY;
    private uint _seq;
    private long _routedEventCount;

    public OwnershipState CurrentState => _stateMachine.CurrentState;
    public AndroidDisplayInfo? AndroidDisplay => _transport?.DeviceDisplay;
    public CrossSurfaceConfig Config => _config;
    public long RoutedEventCount => Interlocked.Read(ref _routedEventCount);

    public event Action<OwnershipState, string>? StateUpdated;
    public event Action<AndroidDisplayInfo>? AndroidDisplayUpdated;
    public event Action<string>? LogMessage;
    public event Action<long>? EventCountUpdated;

    public CrossSurfaceCoordinator()
    {
        _config = SettingsStore.Load();
        _overlayTracker = new OverlayBoundaryTracker(_config.OverlayRegion, exitCooldownMs: 140);

        _stateMachine.StateChanged += OnStateChanged;
        _captureEngine.CheckSpatialEntry = HandleSpatialEntryCheck;
        _captureEngine.EmergencyReleaseRequested += OnEmergencyRelease;
        _captureEngine.ToggleCaptureRequested += OnToggleRequested;
        _captureEngine.DiagnosticLog += msg => LogMessage?.Invoke(msg);
    }

    public void StartCaptureEngine()
    {
        _captureEngine.Start();
        _routingTask = Task.Run(() => RouteEventsLoopAsync(_cts.Token));
        LogMessage?.Invoke($"Win32 capture started. Config: {_config.ActiveMode}, Overlay={_config.OverlayRegion}");
    }

    public void UpdateOverlayConfig(PhysicalRect rect, double pointerGain, bool save = true)
    {
        _config.OverlayRegion = rect;
        _config.OverlayPointerGain = Math.Clamp(pointerGain, 0.3, 2.5);
        _overlayTracker.UpdateOverlayRect(rect);
        if (save)
        {
            SettingsStore.Save(_config);
        }
        LogMessage?.Invoke($"Updated overlay region: X={rect.X}, Y={rect.Y}, W={rect.Width}, H={rect.Height}, Gain={_config.OverlayPointerGain:0.00}x");
    }

    public void SetMode(OperatingMode mode, bool boundaryEnabled)
    {
        _config.ActiveMode = mode;
        _config.EnableBoundarySwitching = boundaryEnabled;
        SettingsStore.Save(_config);
        LogMessage?.Invoke($"Mode={mode}, AutoBoundary={(boundaryEnabled ? "ON" : "OFF")}");
    }

    public async Task ConnectUsbAsync(CancellationToken ct = default)
    {
        if (_transport is { IsConnected: true })
        {
            LogMessage?.Invoke("Already connected.");
            return;
        }

        if (_transport != null)
        {
            await _transport.DisposeAsync();
        }

        var usb = new AdbUsbTransportClient();
        usb.DiagnosticLog += msg => LogMessage?.Invoke(msg);
        usb.DeviceDisplayUpdated += info => AndroidDisplayUpdated?.Invoke(info);
        usb.Disconnected += reason =>
        {
            _enteredViaSpatialOverlay = false;
            _captureEngine.ExitAndroidControl();
            _stateMachine.OnDisconnected(reason);
        };

        _transport = usb;
        await usb.ConnectAsync(ct);
        _stateMachine.OnConnected();
    }

    public async Task DisconnectAsync()
    {
        _enteredViaSpatialOverlay = false;
        _captureEngine.ExitAndroidControl();
        _stateMachine.OnDisconnected("User disconnected");

        if (_transport != null)
        {
            await _transport.DisposeAsync();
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
            LogMessage?.Invoke("Connect an Android device first before switching control.");
        }
    }

    public void EmergencyRelease() => OnEmergencyRelease();

    private bool HandleSpatialEntryCheck(PhysicalPoint pt)
    {
        if (!_config.EnableBoundarySwitching ||
            _config.ActiveMode != OperatingMode.PhysicalOverlay ||
            _stateMachine.CurrentState != OwnershipState.WindowsActive ||
            _transport is not { IsConnected: true })
        {
            return false;
        }

        OverlayEntryDecision decision = _overlayTracker.CheckWindowsPointerEntry(pt, DateTime.UtcNow.Ticks);
        if (!decision.ShouldEnter)
        {
            return false;
        }

        var tr = _stateMachine.SwitchToAndroid($"Entered phone overlay at ({pt.X},{pt.Y})");
        if (!tr.Changed) return false;

        _enteredViaSpatialOverlay = true;
        _activeAndroidModifiers = HidModifierMask.None;
        _gainRemainderX = 0;
        _gainRemainderY = 0;

        _captureEngine.EnterAndroidControl(pt);
        _ = _transport.EnqueueFrameAsync(
            ProtocolCodec.EncodeOwnershipChanged(NextSequence(), OwnershipTarget.Android, modeFlag: 1, decision.NormX16, decision.NormY16));
        return true;
    }

    private void EnterAndroidManual()
    {
        var result = _stateMachine.SwitchToAndroid("Manual hotkey / UI toggle");
        if (!result.Changed) return;

        _enteredViaSpatialOverlay = false;
        _activeAndroidModifiers = HidModifierMask.None;
        _gainRemainderX = 0;
        _gainRemainderY = 0;
        _captureEngine.EnterAndroidControl();
        _ = _transport?.EnqueueFrameAsync(ProtocolCodec.EncodeOwnershipChanged(NextSequence(), OwnershipTarget.Android, modeFlag: 0));
    }

    private void ExitToWindows(string reason, PhysicalPoint? overrideRestore)
    {
        _enteredViaSpatialOverlay = false;
        _overlayTracker.MarkExitedNow(DateTime.UtcNow.Ticks);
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
        _enteredViaSpatialOverlay = false;
        _overlayTracker.MarkExitedNow(DateTime.UtcNow.Ticks);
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
        LogMessage?.Invoke($"State: {tr.PreviousState} -> {tr.CurrentState} ({tr.Reason})");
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

                switch (ev)
                {
                    case MouseMoveDeltaEvent move:
                    {
                        if (_enteredViaSpatialOverlay && _config.ActiveMode == OperatingMode.PhysicalOverlay)
                        {
                            var step = _overlayTracker.ApplyAndroidDelta(move.DeltaX, move.DeltaY, DateTime.UtcNow.Ticks);
                            if (step.Exited)
                            {
                                ExitToWindows($"Exited phone overlay at ({step.ExitBoundaryPoint.X},{step.ExitBoundaryPoint.Y})", step.ExitBoundaryPoint);
                                break;
                            }

                            (double gainX, double gainY) = ComputeEffectiveOverlayGain();
                            (short sdx, short sdy) = ScaleWithRemainder(move.DeltaX, move.DeltaY, gainX, gainY);
                            if (sdx != 0 || sdy != 0)
                            {
                                await _transport.EnqueueMouseMoveRelAsync(sdx, sdy, move.TimestampMs);
                                IncrementEventCounter();
                            }
                        }
                        else
                        {
                            short dx = (short)Math.Clamp(move.DeltaX, short.MinValue, short.MaxValue);
                            short dy = (short)Math.Clamp(move.DeltaY, short.MinValue, short.MaxValue);
                            await _transport.EnqueueMouseMoveRelAsync(dx, dy, move.TimestampMs);
                            IncrementEventCounter();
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
            LogMessage?.Invoke($"Event router error: {ex.Message}");
        }
    }

    private (double GainX, double GainY) ComputeEffectiveOverlayGain()
    {
        var rect = _config.OverlayRegion;
        var android = _transport?.DeviceDisplay;
        if (android == null || rect.Width <= 0 || rect.Height <= 0)
        {
            return (_config.OverlayPointerGain, _config.OverlayPointerGain);
        }

        // Map physical overlay span to full Android display span (~0.55 HID dots per Android pixel at moderate speed).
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
        _captureEngine.ExitAndroidControl();
        _cts.Cancel();
        _captureEngine.Dispose();

        if (_routingTask != null)
        {
            await Task.WhenAny(_routingTask, Task.Delay(500));
        }

        if (_transport != null)
        {
            await _transport.DisposeAsync();
        }

        _cts.Dispose();
    }
}
