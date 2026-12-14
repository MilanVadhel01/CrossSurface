namespace CrossSurface.Core.Input;

public enum MouseButtonKind : byte
{
    Left = 1,
    Right = 2,
    Middle = 3,
    XButton1 = 4,
    XButton2 = 5
}

public enum InputAction : byte
{
    Up = 0,
    Down = 1
}

[Flags]
public enum HidModifierMask : byte
{
    None = 0,
    LeftControl = 1 << 0,
    LeftShift = 1 << 1,
    LeftAlt = 1 << 2,
    LeftGui = 1 << 3,
    RightControl = 1 << 4,
    RightShift = 1 << 5,
    RightAlt = 1 << 6,
    RightGui = 1 << 7
}

public abstract record CapturedInputEvent(uint TimestampMs);

public sealed record MouseMoveDeltaEvent(int DeltaX, int DeltaY, int VirtualScreenX, int VirtualScreenY, uint TimestampMs)
    : CapturedInputEvent(TimestampMs);

public sealed record MouseButtonEvent(MouseButtonKind Button, InputAction Action, uint TimestampMs)
    : CapturedInputEvent(TimestampMs);

public sealed record MouseScrollEvent(int VerticalDelta, int HorizontalDelta, uint TimestampMs)
    : CapturedInputEvent(TimestampMs);

public sealed record KeyInputEvent(ushort VirtualKey, ushort ScanCode, bool IsExtended, InputAction Action, uint TimestampMs)
    : CapturedInputEvent(TimestampMs);
