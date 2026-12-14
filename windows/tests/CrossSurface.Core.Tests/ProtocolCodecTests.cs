using CrossSurface.Core.Input;
using CrossSurface.Core.Protocol;
using CrossSurface.Core.StateMachine;

namespace CrossSurface.Core.Tests;

public sealed class ProtocolCodecTests
{
    [Fact]
    public async Task RoundTrip_MouseMoveRel_PreservesFields()
    {
        byte[] bytes = ProtocolCodec.EncodeMouseMoveRel(42, -15, 27, 987654);
        using var ms = new MemoryStream(bytes);

        ProtocolFrame? frame = await ProtocolCodec.ReadFrameAsync(ms, CancellationToken.None);

        Assert.NotNull(frame);
        Assert.Equal(MessageType.MouseMoveRel, frame!.Type);
        Assert.Equal(42u, frame.Sequence);
        Assert.Equal(8, frame.Payload.Length);
        Assert.Equal(-15, BitConverter.ToInt16(frame.Payload, 0));
        Assert.Equal(27, BitConverter.ToInt16(frame.Payload, 2));
        Assert.Equal(987654u, BitConverter.ToUInt32(frame.Payload, 4));
    }

    [Fact]
    public async Task RoundTrip_KeyEvent_PreservesHidAndModifiers()
    {
        byte[] bytes = ProtocolCodec.EncodeKeyEvent(
            7,
            0x06,
            0x43,
            InputAction.Down,
            HidModifierMask.LeftControl | HidModifierMask.LeftShift,
            1234);

        using var ms = new MemoryStream(bytes);
        ProtocolFrame? frame = await ProtocolCodec.ReadFrameAsync(ms, CancellationToken.None);

        Assert.NotNull(frame);
        Assert.Equal(MessageType.KeyEvent, frame!.Type);
        Assert.Equal(0x06, frame.Payload[0]);
        Assert.Equal(0x43, BitConverter.ToUInt16(frame.Payload, 1));
        Assert.Equal((byte)InputAction.Down, frame.Payload[3]);
        Assert.Equal((byte)(HidModifierMask.LeftControl | HidModifierMask.LeftShift), frame.Payload[4]);
    }

    [Fact]
    public async Task ReadFrame_InvalidMagic_ThrowsInvalidData()
    {
        byte[] bad = [0x00, 0x00, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0];
        using var ms = new MemoryStream(bad);

        await Assert.ThrowsAsync<InvalidDataException>(() => ProtocolCodec.ReadFrameAsync(ms, CancellationToken.None));
    }

    [Fact]
    public async Task RoundTrip_ClipboardText_PreservesUtf8AndSha256()
    {
        const string sample = "Hello CrossSurface 📋 123";
        byte[] bytes = ProtocolCodec.EncodeClipboardText(99, sample);
        using var ms = new MemoryStream(bytes);

        ProtocolFrame? frame = await ProtocolCodec.ReadFrameAsync(ms, CancellationToken.None);

        Assert.NotNull(frame);
        Assert.Equal(MessageType.ClipboardText, frame!.Type);
        var decoded = ProtocolCodec.DecodeClipboardText(frame.Payload);
        Assert.Equal(sample, decoded.Text);
        Assert.Equal(32, decoded.Sha256.Length);
    }
}
