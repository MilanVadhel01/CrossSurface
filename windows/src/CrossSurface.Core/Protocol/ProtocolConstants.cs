namespace CrossSurface.Core.Protocol;

public static class ProtocolConstants
{
    public const byte Magic0 = (byte)'C';
    public const byte Magic1 = (byte)'S';
    public const byte Version = 1;
    public const int HeaderSize = 12;
    public const int MaxPayloadBytes = 1024 * 1024;
}

public enum MessageType : byte
{
    Hello = 0x01,
    HelloAck = 0x02,
    Heartbeat = 0x03,
    HeartbeatAck = 0x04,
    OwnershipChanged = 0x05,
    ReleaseAll = 0x06,
    AuthChallenge = 0x07,
    AuthResponse = 0x08,
    AuthResult = 0x09,

    MouseMoveRel = 0x10,
    MouseMoveAbs = 0x11,
    MouseButton = 0x12,
    MouseScroll = 0x13,

    KeyEvent = 0x20,

    ClipboardText = 0x30,
    DeviceMetrics = 0x40,
    ErrorReport = 0xFF
}
