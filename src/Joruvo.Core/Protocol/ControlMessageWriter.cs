using System.Buffers.Binary;
using System.Text;

namespace Joruvo.Core.Protocol;

/// <summary>Clipboard request type for GET_CLIPBOARD.</summary>
public enum CopyKey : byte
{
    None = 0,
    Copy = 1,
    Cut = 2,
}

/// <summary>
/// Serializes scrcpy control messages (client to device). All fields are big-endian.
/// Wire format verified against scrcpy v5.0.1.
/// </summary>
public static class ControlMessageWriter
{
    public static byte[] KeyCode(
        KeyEventAction action,
        int keyCode,
        uint repeat = 0,
        MetaState metaState = MetaState.None)
    {
        var buffer = new byte[14];
        buffer[0] = (byte)ControlMessageType.InjectKeyCode;
        buffer[1] = (byte)action;
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(2), keyCode);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(6), repeat);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(10), (uint)metaState);
        return buffer;
    }

    public static byte[] Text(string text)
    {
        var payload = Utf8Text.TruncateBytes(text, ScrcpyProtocol.MaxTextLength);
        var buffer = new byte[5 + payload.Length];
        buffer[0] = (byte)ControlMessageType.InjectText;
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(1), payload.Length);
        payload.CopyTo(buffer.AsSpan(5));
        return buffer;
    }

    public static byte[] Touch(
        MotionAction action,
        long pointerId,
        int x,
        int y,
        int screenWidth,
        int screenHeight,
        float pressure = 1.0f,
        MotionButton buttons = MotionButton.None,
        MotionButton actionButton = MotionButton.None)
    {
        if (screenWidth is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(screenWidth));
        }

        if (screenHeight is < 0 or > ushort.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(screenHeight));
        }

        var buffer = new byte[32];
        buffer[0] = (byte)ControlMessageType.InjectTouchEvent;
        buffer[1] = (byte)action;
        BinaryPrimitives.WriteUInt64BigEndian(buffer.AsSpan(2), unchecked((ulong)pointerId));
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(10), x);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(14), y);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(18), (ushort)screenWidth);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(20), (ushort)screenHeight);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(22), PressureToU16(pressure));
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(24), (uint)actionButton);
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(28), (uint)buttons);
        return buffer;
    }

    public static byte[] Scroll(
        int x,
        int y,
        int screenWidth,
        int screenHeight,
        float hscroll,
        float vscroll,
        MotionButton buttons = MotionButton.None)
    {
        var buffer = new byte[21];
        buffer[0] = (byte)ControlMessageType.InjectScrollEvent;
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(1), x);
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(5), y);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(9), (ushort)screenWidth);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(11), (ushort)screenHeight);
        BinaryPrimitives.WriteInt16BigEndian(buffer.AsSpan(13), ScrollToI16(hscroll));
        BinaryPrimitives.WriteInt16BigEndian(buffer.AsSpan(15), ScrollToI16(vscroll));
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(17), (uint)buttons);
        return buffer;
    }

    public static byte[] BackOrScreenOn(KeyEventAction action)
    {
        return [(byte)ControlMessageType.BackOrScreenOn, (byte)action];
    }

    public static byte[] Command(ControlMessageType type)
    {
        return [(byte)type];
    }

    public static byte[] GetClipboard(CopyKey copyKey)
    {
        return [(byte)ControlMessageType.GetClipboard, (byte)copyKey];
    }

    public static byte[] SetClipboard(ulong sequence, bool paste, string text)
    {
        var payload = Utf8Text.TruncateBytes(text, ScrcpyProtocol.MaxClipboardTextLength);
        var buffer = new byte[14 + payload.Length];
        buffer[0] = (byte)ControlMessageType.SetClipboard;
        BinaryPrimitives.WriteUInt64BigEndian(buffer.AsSpan(1), sequence);
        buffer[9] = paste ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(10), payload.Length);
        payload.CopyTo(buffer.AsSpan(14));
        return buffer;
    }

    public static byte[] SetDisplayPower(bool on)
    {
        return [(byte)ControlMessageType.SetDisplayPower, on ? (byte)1 : (byte)0];
    }

    public static byte[] StartApp(string name)
    {
        var payload = Utf8Text.TruncateBytes(name, byte.MaxValue);
        var buffer = new byte[1 + 1 + payload.Length];
        buffer[0] = (byte)ControlMessageType.StartApp;
        buffer[1] = (byte)payload.Length;
        payload.CopyTo(buffer.AsSpan(2));
        return buffer;
    }

    public static byte[] RotateDevice()
    {
        return [(byte)ControlMessageType.RotateDevice];
    }

    public static byte[] ResetVideo()
    {
        return [(byte)ControlMessageType.ResetVideo];
    }

    public static byte[] UhidCreate(
        ushort id,
        ushort vendorId,
        ushort productId,
        string name,
        ReadOnlySpan<byte> descriptor)
    {
        if (descriptor.Length > ScrcpyProtocol.UhidMaxDescriptorSize)
        {
            throw new ArgumentOutOfRangeException(nameof(descriptor));
        }

        var nameBytes = Utf8Text.TruncateBytes(name, ScrcpyProtocol.UhidMaxNameLength);
        var buffer = new byte[10 + nameBytes.Length + descriptor.Length];
        buffer[0] = (byte)ControlMessageType.UhidCreate;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(1), id);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(3), vendorId);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(5), productId);
        buffer[7] = (byte)nameBytes.Length;
        nameBytes.CopyTo(buffer.AsSpan(8));
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(8 + nameBytes.Length), (ushort)descriptor.Length);
        descriptor.CopyTo(buffer.AsSpan(10 + nameBytes.Length));
        return buffer;
    }

    public static byte[] UhidInput(ushort id, ReadOnlySpan<byte> data)
    {
        if (data.Length > ScrcpyProtocol.UhidMaxReportSize)
        {
            throw new ArgumentOutOfRangeException(nameof(data));
        }

        var buffer = new byte[5 + data.Length];
        buffer[0] = (byte)ControlMessageType.UhidInput;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(1), id);
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(3), (ushort)data.Length);
        data.CopyTo(buffer.AsSpan(5));
        return buffer;
    }

    public static byte[] UhidDestroy(ushort id)
    {
        var buffer = new byte[3];
        buffer[0] = (byte)ControlMessageType.UhidDestroy;
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(1), id);
        return buffer;
    }

    private static ushort PressureToU16(float pressure)
    {
        var value = Math.Clamp(pressure, 0f, 1f) * 65535f;
        return (ushort)MathF.Round(value);
    }

    private static short ScrollToI16(float value)
    {
        // scrcpy accepts [-16, 16], normalizes to [-1, 1] and encodes as i16 fixed point.
        var normalized = Math.Clamp(value / 16f, -1f, 1f);
        var fixedPoint = MathF.Round(normalized * 32768f);
        return (short)Math.Clamp(fixedPoint, -32768f, 32767f);
    }
}
