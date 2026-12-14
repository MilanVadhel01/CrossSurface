using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CrossSurface.Core.Input;
using CrossSurface.Core.StateMachine;

namespace CrossSurface.Core.Protocol;

public sealed record ProtocolFrame(MessageType Type, uint Sequence, byte[] Payload);

public sealed record HelloPayload(string DeviceName, string ClientRole, string ProtocolVersion);

public sealed record DeviceMetricsPayload(int WidthPx, int HeightPx, int Rotation, int DensityDpi, bool UhidAvailable);

public sealed record ClipboardTextPayload(byte[] Sha256, string Text);

public static class ProtocolCodec
{
    public static byte[] EncodeFrame(MessageType type, uint sequence, ReadOnlySpan<byte> payload)
    {
        if (payload.Length > ProtocolConstants.MaxPayloadBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), "Payload exceeds MaxPayloadBytes.");
        }

        byte[] buffer = new byte[ProtocolConstants.HeaderSize + payload.Length];
        buffer[0] = ProtocolConstants.Magic0;
        buffer[1] = ProtocolConstants.Magic1;
        buffer[2] = ProtocolConstants.Version;
        buffer[3] = (byte)type;
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4, 4), sequence);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8, 4), (uint)payload.Length);
        payload.CopyTo(buffer.AsSpan(ProtocolConstants.HeaderSize));
        return buffer;
    }

    public static async Task<ProtocolFrame?> ReadFrameAsync(Stream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[ProtocolConstants.HeaderSize];
        if (!await ReadExactAsync(stream, header, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        if (header[0] != ProtocolConstants.Magic0 || header[1] != ProtocolConstants.Magic1)
        {
            throw new InvalidDataException($"Invalid CrossSurface magic bytes: 0x{header[0]:X2} 0x{header[1]:X2}");
        }

        if (header[2] != ProtocolConstants.Version)
        {
            throw new InvalidDataException($"Unsupported protocol version: {header[2]}");
        }

        var type = (MessageType)header[3];
        uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(8, 4));

        if (length > ProtocolConstants.MaxPayloadBytes)
        {
            throw new InvalidDataException($"Frame payload length {length} exceeds maximum allowed.");
        }

        byte[] payload = length == 0 ? Array.Empty<byte>() : new byte[length];
        if (length > 0 && !await ReadExactAsync(stream, payload, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new ProtocolFrame(type, sequence, payload);
    }

    public static byte[] EncodeHello(uint sequence, HelloPayload hello)
    {
        byte[] json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(hello));
        return EncodeFrame(MessageType.Hello, sequence, json);
    }

    public static byte[] EncodeMouseMoveRel(uint sequence, short deltaX, short deltaY, uint timestampMs)
    {
        Span<byte> payload = stackalloc byte[8];
        BinaryPrimitives.WriteInt16LittleEndian(payload[..2], deltaX);
        BinaryPrimitives.WriteInt16LittleEndian(payload[2..4], deltaY);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[4..8], timestampMs);
        return EncodeFrame(MessageType.MouseMoveRel, sequence, payload);
    }

    public static byte[] EncodeMouseMoveAbs(uint sequence, ushort normalizedX, ushort normalizedY, uint timestampMs)
    {
        Span<byte> payload = stackalloc byte[8];
        BinaryPrimitives.WriteUInt16LittleEndian(payload[..2], normalizedX);
        BinaryPrimitives.WriteUInt16LittleEndian(payload[2..4], normalizedY);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[4..8], timestampMs);
        return EncodeFrame(MessageType.MouseMoveAbs, sequence, payload);
    }

    public static byte[] EncodeMouseButton(uint sequence, MouseButtonKind button, InputAction action, uint timestampMs)
    {
        Span<byte> payload = stackalloc byte[6];
        payload[0] = (byte)button;
        payload[1] = (byte)action;
        BinaryPrimitives.WriteUInt32LittleEndian(payload[2..6], timestampMs);
        return EncodeFrame(MessageType.MouseButton, sequence, payload);
    }

    public static byte[] EncodeMouseScroll(uint sequence, short verticalSteps, short horizontalSteps, uint timestampMs)
    {
        Span<byte> payload = stackalloc byte[8];
        BinaryPrimitives.WriteInt16LittleEndian(payload[..2], verticalSteps);
        BinaryPrimitives.WriteInt16LittleEndian(payload[2..4], horizontalSteps);
        BinaryPrimitives.WriteUInt32LittleEndian(payload[4..8], timestampMs);
        return EncodeFrame(MessageType.MouseScroll, sequence, payload);
    }

    public static byte[] EncodeKeyEvent(
        uint sequence,
        byte hidUsage,
        ushort virtualKey,
        InputAction action,
        HidModifierMask modifiers,
        uint timestampMs)
    {
        Span<byte> payload = stackalloc byte[9];
        payload[0] = hidUsage;
        BinaryPrimitives.WriteUInt16LittleEndian(payload[1..3], virtualKey);
        payload[3] = (byte)action;
        payload[4] = (byte)modifiers;
        BinaryPrimitives.WriteUInt32LittleEndian(payload[5..9], timestampMs);
        return EncodeFrame(MessageType.KeyEvent, sequence, payload);
    }

    public static byte[] EncodeOwnershipChanged(
        uint sequence,
        OwnershipTarget target,
        byte modeFlag = 0,
        ushort entryNormX = 0,
        ushort entryNormY = 0,
        HidModifierMask initialModifiers = HidModifierMask.None)
    {
        Span<byte> payload = stackalloc byte[7];
        payload[0] = (byte)target;
        payload[1] = modeFlag;
        BinaryPrimitives.WriteUInt16LittleEndian(payload[2..4], entryNormX);
        BinaryPrimitives.WriteUInt16LittleEndian(payload[4..6], entryNormY);
        payload[6] = (byte)initialModifiers;
        return EncodeFrame(MessageType.OwnershipChanged, sequence, payload);
    }

    public static byte[] EncodeReleaseAll(uint sequence) => EncodeFrame(MessageType.ReleaseAll, sequence, ReadOnlySpan<byte>.Empty);

    public static byte[] EncodeHeartbeat(uint sequence) => EncodeHeartbeat(sequence, Environment.TickCount64);

    public static byte[] EncodeHeartbeat(uint sequence, long clientTimestampMs)
    {
        Span<byte> payload = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(payload, clientTimestampMs);
        return EncodeFrame(MessageType.Heartbeat, sequence, payload);
    }

    public static long DecodeHeartbeatTimestamp(ReadOnlySpan<byte> payload) =>
        payload.Length >= 8 ? BinaryPrimitives.ReadInt64LittleEndian(payload[..8]) : 0;

    public static byte[] EncodeAuthResponse(uint sequence, ReadOnlySpan<byte> clientNonce, ReadOnlySpan<byte> hmac)
    {
        byte[] payload = new byte[clientNonce.Length + hmac.Length];
        clientNonce.CopyTo(payload.AsSpan(0, clientNonce.Length));
        hmac.CopyTo(payload.AsSpan(clientNonce.Length, hmac.Length));
        return EncodeFrame(MessageType.AuthResponse, sequence, payload);
    }

    public static byte[] EncodeClipboardText(uint sequence, string text)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        byte[] hash = SHA256.HashData(utf8);
        byte[] payload = new byte[32 + utf8.Length];
        hash.CopyTo(payload, 0);
        utf8.CopyTo(payload, 32);
        return EncodeFrame(MessageType.ClipboardText, sequence, payload);
    }

    public static ClipboardTextPayload DecodeClipboardText(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 32)
        {
            throw new InvalidDataException("ClipboardText payload missing SHA-256 header.");
        }

        byte[] hash = payload[..32].ToArray();
        string text = Encoding.UTF8.GetString(payload[32..]);
        return new ClipboardTextPayload(hash, text);
    }

    public static DeviceMetricsPayload DecodeDeviceMetrics(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 10)
        {
            throw new InvalidDataException("DeviceMetrics payload too short.");
        }

        ushort width = BinaryPrimitives.ReadUInt16LittleEndian(payload[..2]);
        ushort height = BinaryPrimitives.ReadUInt16LittleEndian(payload[2..4]);
        byte rotation = payload[4];
        ushort dpi = BinaryPrimitives.ReadUInt16LittleEndian(payload[5..7]);
        bool uhidAvailable = payload[9] != 0;
        return new DeviceMetricsPayload(width, height, rotation, dpi, uhidAvailable);
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }
            offset += read;
        }
        return true;
    }
}
