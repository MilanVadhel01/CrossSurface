using CrossSurface.Core.Input;
using CrossSurface.Core.StateMachine;

namespace CrossSurface.Core.Tests;

public sealed class OwnershipStateMachineTests
{
    [Fact]
    public void EmergencyRelease_FlushesHeldButtonsAndKeys_AndReturnsToWindows()
    {
        var sm = new OwnershipStateMachine();
        Assert.True(sm.OnConnected().Changed);
        Assert.True(sm.SwitchToAndroid("Test").Changed);

        sm.TrackAndroidButton(MouseButtonKind.Left, InputAction.Down);
        sm.TrackAndroidKey(0x41, InputAction.Down);
        sm.TrackAndroidKey(0xA2, InputAction.Down);

        TransitionResult result = sm.TriggerEmergencyRelease();

        Assert.True(result.Changed);
        Assert.Equal(OwnershipState.WindowsActive, result.CurrentState);
        Assert.Contains(MouseButtonKind.Left, result.ReleasedButtons);
        Assert.Contains((ushort)0x41, result.ReleasedVirtualKeys);
        Assert.Contains((ushort)0xA2, result.ReleasedVirtualKeys);

        var (buttons, keys) = sm.GetHeldAndroidInputsSnapshot();
        Assert.Empty(buttons);
        Assert.Empty(keys);
    }

    [Fact]
    public void DisconnectDuringActiveControl_FlushesHeldInputs_AndMovesToDisconnected()
    {
        var sm = new OwnershipStateMachine();
        sm.OnConnected();
        sm.SwitchToAndroid();
        sm.TrackAndroidButton(MouseButtonKind.Right, InputAction.Down);

        TransitionResult result = sm.OnDisconnected("USB unplugged");

        Assert.True(result.Changed);
        Assert.Equal(OwnershipState.Disconnected, result.CurrentState);
        Assert.Contains(MouseButtonKind.Right, result.ReleasedButtons);
    }

    [Fact]
    public void SwitchToAndroid_WhileDisconnected_IsRejected()
    {
        var sm = new OwnershipStateMachine();
        TransitionResult result = sm.SwitchToAndroid();

        Assert.False(result.Changed);
        Assert.Equal(OwnershipState.Disconnected, result.CurrentState);
    }
}
