using CrossSurface.Core.Input;
using CrossSurface.Core.Layout;
using CrossSurface.Core.Protocol;
using CrossSurface.Core.StateMachine;
using CrossSurface.Transport;
using CrossSurface.Win32;

namespace CrossSurface.App;

/// <summary>
/// Coordinates Win32 input capture, the OwnershipStateMachine, and the active Android transport.
/// </summary>
public sealed class CrossSurfaceCoordinator : IAsyncDisposable
{
    private readonly OwnershipStateMachine _stateMachine = new();
    private readonly WindowsInputCaptureEngine _captureEngine = new();
    private readonly CancellationTokenSource _cts = new();

    private ITransportClient? _transport;
    private Task? _routingTask;
    private HidModifierMask _activeAndroidModifiers = HidModifierMask.None;
    private uint _seq;
    private long _routedEventCount;

    public OwnershipState CurrentState => _stateMachine.CurrentState;
    public AndroidDisplayInfo? AndroidDisplay => _transport?.DeviceDisplay;
    public long RoutedEventCount => Interlocked.Read(ref _routedEventCount);

    public event Action<OwnershipState, string>? StateUpdated;
    public event Action<AndroidDisplayInfo>? AndroidDisplayUpdated;
    public event Action<string>? LogMessage;
    public event Action<long>? EventCountUpdated;

    public CrossSurfaceCoordinator()
    {
        _stateMachine.StateChanged += OnStateChanged;
        _captureEngine.EmergencyReleaseRequested += OnEmergencyRelease;
        _captureEngine.ToggleCaptureRequested += OnToggleRequested;
        _captureEngine.DiagnosticLog += msg => LogMessage?.Invoke(msg);
    }

    public void StartCaptureEngine()
    {
        _captureEngine.Start();
        _routingTask = Task.Run(() => RouteEventsLoopAsync(_cts.Token));
        LogMessage?.Invoke("Win32 low-level mouse & keyboard capture engine started.");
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
            _captureEngine.ExitAndroidControl();
            _stateMachine.OnDisconnected(reason);
        };

        _transport = usb;
        await usb.ConnectAsync(ct);
        _stateMachine.OnConnected();
    }

    public async Task DisconnectAsync()
    {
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
            EnterAndroid();
        }
        else if (_stateMachine.IsAndroidControlling)
        {
            ExitToWindows("Manual toggle back to Windows");
        }
        else
        {
            LogMessage?.Invoke("Connect an Android device first before switching control.");
        }
    }

    public void EmergencyRelease()
    {
        OnEmergencyRelease();
    }

    private void EnterAndroid()
    {
        var result = _stateMachine.SwitchToAndroid("Manual M2 hotkey / UI toggle");
        if (!result.Changed) return;

        _activeAndroidModifiers = HidModifierMask.None;
        _captureEngine.EnterAndroidControl();
        _ = _transport?.EnqueueFrameAsync(ProtocolCodec.EncodeOwnershipChanged(NextSequence(), OwnershipTarget.Android));
    }

    private void ExitToWindows(string reason)
    {
        _captureEngine.ExitAndroidControl();
        var result = _stateMachine.SwitchToWindows(reason);
        if (!result.Changed) return;

        _activeAndroidModifiers = HidModifierMask.None;
        _ = _transport?.EnqueueFrameAsync(ProtocolCodec.EncodeReleaseAll(NextSequence()));
        _ = _transport?.EnqueueFrameAsync(ProtocolCodec.EncodeOwnershipChanged(NextSequence(), OwnershipTarget.Windows));
    }

    private void OnToggleRequested() => ToggleControl();

    private void OnEmergencyRelease()
    {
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
                        short dx = (short)Math.Clamp(move.DeltaX, short.MinValue, short.MaxValue);
                        short dy = (short)Math.Clamp(move.DeltaY, short.MinValue, short.MaxValue);
                        await _transport.EnqueueMouseMoveRelAsync(dx, dy, move.TimestampMs);
                        IncrementEventCounter();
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
