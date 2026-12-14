using CrossSurface.Core.Input;

namespace CrossSurface.Core.StateMachine;

public enum OwnershipState
{
    Disconnected = 0,
    WindowsActive = 1,
    TransitioningToAndroid = 2,
    AndroidActive = 3,
    TransitioningToWindows = 4,
    ErrorRecovery = 5
}

public enum OwnershipTarget : byte
{
    Windows = 0,
    Android = 1
}

public sealed record TransitionResult(
    bool Changed,
    OwnershipState PreviousState,
    OwnershipState CurrentState,
    IReadOnlyCollection<MouseButtonKind> ReleasedButtons,
    IReadOnlyCollection<ushort> ReleasedVirtualKeys,
    string Reason);

/// <summary>
/// Thread-safe input ownership state machine shared by Physical Overlay and Side-by-Side modes.
/// Guarantees held keys/buttons are tracked and flushed on every transition, emergency release, or disconnect.
/// </summary>
public sealed class OwnershipStateMachine
{
    private readonly object _gate = new();
    private readonly HashSet<MouseButtonKind> _heldAndroidButtons = new();
    private readonly HashSet<ushort> _heldAndroidKeys = new();

    public OwnershipState CurrentState { get; private set; } = OwnershipState.Disconnected;

    public bool IsAndroidControlling
    {
        get
        {
            lock (_gate)
            {
                return CurrentState == OwnershipState.AndroidActive ||
                       CurrentState == OwnershipState.TransitioningToAndroid;
            }
        }
    }

    public event Action<TransitionResult>? StateChanged;

    public TransitionResult OnConnected()
    {
        TransitionResult result;
        lock (_gate)
        {
            if (CurrentState != OwnershipState.Disconnected && CurrentState != OwnershipState.ErrorRecovery)
            {
                return new TransitionResult(false, CurrentState, CurrentState, Array.Empty<MouseButtonKind>(), Array.Empty<ushort>(), "Already connected");
            }

            var prev = CurrentState;
            _heldAndroidButtons.Clear();
            _heldAndroidKeys.Clear();
            CurrentState = OwnershipState.WindowsActive;
            result = new TransitionResult(true, prev, CurrentState, Array.Empty<MouseButtonKind>(), Array.Empty<ushort>(), "Transport connected");
        }

        StateChanged?.Invoke(result);
        return result;
    }

    public TransitionResult SwitchToAndroid(string reason = "Entered Android control")
    {
        TransitionResult? completed = null;
        lock (_gate)
        {
            if (CurrentState != OwnershipState.WindowsActive)
            {
                return new TransitionResult(false, CurrentState, CurrentState, Array.Empty<MouseButtonKind>(), Array.Empty<ushort>(), $"Cannot enter Android from {CurrentState}");
            }

            CurrentState = OwnershipState.TransitioningToAndroid;
            _heldAndroidButtons.Clear();
            _heldAndroidKeys.Clear();
            CurrentState = OwnershipState.AndroidActive;
            completed = new TransitionResult(true, OwnershipState.WindowsActive, CurrentState, Array.Empty<MouseButtonKind>(), Array.Empty<ushort>(), reason);
        }

        StateChanged?.Invoke(completed);
        return completed;
    }

    public TransitionResult SwitchToWindows(string reason = "Returned to Windows")
    {
        TransitionResult completed;
        lock (_gate)
        {
            if (CurrentState is not (OwnershipState.AndroidActive or OwnershipState.TransitioningToAndroid))
            {
                return new TransitionResult(false, CurrentState, CurrentState, Array.Empty<MouseButtonKind>(), Array.Empty<ushort>(), $"Cannot return to Windows from {CurrentState}");
            }

            var prev = CurrentState;
            CurrentState = OwnershipState.TransitioningToWindows;
            var buttons = _heldAndroidButtons.ToArray();
            var keys = _heldAndroidKeys.ToArray();
            _heldAndroidButtons.Clear();
            _heldAndroidKeys.Clear();
            CurrentState = OwnershipState.WindowsActive;
            completed = new TransitionResult(true, prev, CurrentState, buttons, keys, reason);
        }

        StateChanged?.Invoke(completed);
        return completed;
    }

    public TransitionResult TriggerEmergencyRelease()
    {
        TransitionResult completed;
        lock (_gate)
        {
            if (CurrentState == OwnershipState.Disconnected || CurrentState == OwnershipState.WindowsActive)
            {
                return new TransitionResult(false, CurrentState, CurrentState, Array.Empty<MouseButtonKind>(), Array.Empty<ushort>(), "Already released");
            }

            var prev = CurrentState;
            CurrentState = OwnershipState.TransitioningToWindows;
            var buttons = _heldAndroidButtons.ToArray();
            var keys = _heldAndroidKeys.ToArray();
            _heldAndroidButtons.Clear();
            _heldAndroidKeys.Clear();
            CurrentState = OwnershipState.WindowsActive;
            completed = new TransitionResult(true, prev, CurrentState, buttons, keys, "Emergency release hotkey triggered");
        }

        StateChanged?.Invoke(completed);
        return completed;
    }

    public TransitionResult OnDisconnected(string reason = "Transport disconnected")
    {
        TransitionResult completed;
        lock (_gate)
        {
            var prev = CurrentState;
            if (prev == OwnershipState.Disconnected)
            {
                return new TransitionResult(false, prev, prev, Array.Empty<MouseButtonKind>(), Array.Empty<ushort>(), "Already disconnected");
            }

            CurrentState = OwnershipState.ErrorRecovery;
            var buttons = _heldAndroidButtons.ToArray();
            var keys = _heldAndroidKeys.ToArray();
            _heldAndroidButtons.Clear();
            _heldAndroidKeys.Clear();
            CurrentState = OwnershipState.Disconnected;
            completed = new TransitionResult(true, prev, CurrentState, buttons, keys, reason);
        }

        StateChanged?.Invoke(completed);
        return completed;
    }

    public void TrackAndroidButton(MouseButtonKind button, InputAction action)
    {
        lock (_gate)
        {
            if (CurrentState != OwnershipState.AndroidActive) return;
            if (action == InputAction.Down) _heldAndroidButtons.Add(button);
            else _heldAndroidButtons.Remove(button);
        }
    }

    public void TrackAndroidKey(ushort virtualKey, InputAction action)
    {
        lock (_gate)
        {
            if (CurrentState != OwnershipState.AndroidActive) return;
            if (action == InputAction.Down) _heldAndroidKeys.Add(virtualKey);
            else _heldAndroidKeys.Remove(virtualKey);
        }
    }

    public (IReadOnlyCollection<MouseButtonKind> Buttons, IReadOnlyCollection<ushort> Keys) GetHeldAndroidInputsSnapshot()
    {
        lock (_gate)
        {
            return (_heldAndroidButtons.ToArray(), _heldAndroidKeys.ToArray());
        }
    }
}
