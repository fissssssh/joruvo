using System.Buffers.Binary;
using Joruvo.Core.Protocol;

namespace Joruvo.Core.Tests;

public sealed class ControlMessageTests
{
    [Fact]
    public void KeyCode_MatchesScrcpyGoldenBytes()
    {
        var actual = ControlMessageWriter.KeyCode(
            KeyEventAction.Up,
            AndroidKeyCode.Enter,
            repeat: 5,
            metaState: MetaState.ShiftOn | MetaState.ShiftLeftOn);

        byte[] expected =
        [
            0x00, // INJECT_KEYCODE
            0x01, // ACTION_UP
            0x00, 0x00, 0x00, 0x42, // KEYCODE_ENTER
            0x00, 0x00, 0x00, 0x05, // repeat
            0x00, 0x00, 0x00, 0x41, // SHIFT_ON | SHIFT_LEFT_ON
        ];

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Touch_MatchesScrcpyGoldenBytes()
    {
        var actual = ControlMessageWriter.Touch(
            MotionAction.Down,
            pointerId: 0x1234567887654321,
            x: 100,
            y: 200,
            screenWidth: 1080,
            screenHeight: 1920,
            pressure: 1.0f,
            buttons: MotionButton.Primary,
            actionButton: MotionButton.Primary);

        byte[] expected =
        [
            0x02, // INJECT_TOUCH_EVENT
            0x00, // ACTION_DOWN
            0x12, 0x34, 0x56, 0x78, 0x87, 0x65, 0x43, 0x21, // pointer id
            0x00, 0x00, 0x00, 0x64, // x = 100
            0x00, 0x00, 0x00, 0xC8, // y = 200
            0x04, 0x38, // width = 1080
            0x07, 0x80, // height = 1920
            0xFF, 0xFF, // pressure = 1.0
            0x00, 0x00, 0x00, 0x01, // action button = PRIMARY
            0x00, 0x00, 0x00, 0x01, // buttons = PRIMARY
        ];

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Scroll_MatchesScrcpyGoldenBytes()
    {
        var actual = ControlMessageWriter.Scroll(
            x: 260,
            y: 1026,
            screenWidth: 1080,
            screenHeight: 1920,
            hscroll: 16,
            vscroll: -16,
            buttons: MotionButton.Primary);

        byte[] expected =
        [
            0x03, // INJECT_SCROLL_EVENT
            0x00, 0x00, 0x01, 0x04, // x = 260
            0x00, 0x00, 0x04, 0x02, // y = 1026
            0x04, 0x38, // width = 1080
            0x07, 0x80, // height = 1920
            0x7F, 0xFF, // hscroll = 16
            0x80, 0x00, // vscroll = -16
            0x00, 0x00, 0x00, 0x01, // buttons
        ];

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Text_MatchesScrcpyGoldenBytes()
    {
        var actual = ControlMessageWriter.Text("hello, world!");

        byte[] expected =
        [
            0x01, // INJECT_TEXT
            0x00, 0x00, 0x00, 0x0D, // length = 13
            (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o', (byte)',',
            (byte)' ', (byte)'w', (byte)'o', (byte)'r', (byte)'l', (byte)'d', (byte)'!',
        ];

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void SetClipboard_MatchesScrcpyGoldenBytes()
    {
        var actual = ControlMessageWriter.SetClipboard(
            sequence: 0x0102030405060708,
            paste: true,
            text: "hello, world!");

        byte[] expected =
        [
            0x09, // SET_CLIPBOARD
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08, // sequence
            0x01, // paste
            0x00, 0x00, 0x00, 0x0D, // length
            (byte)'h', (byte)'e', (byte)'l', (byte)'l', (byte)'o', (byte)',',
            (byte)' ', (byte)'w', (byte)'o', (byte)'r', (byte)'l', (byte)'d', (byte)'!',
        ];

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Text_TruncatesAtUtf8Boundary()
    {
        var text = new string('a', 299) + "中";
        var message = ControlMessageWriter.Text(text);

        // 1 type byte + 4 length bytes + 299 ASCII bytes; the 3-byte CJK char does not fit.
        Assert.Equal(5 + 299, message.Length);
        var decoded = System.Text.Encoding.UTF8.GetString(message, 5, message.Length - 5);
        Assert.Equal(new string('a', 299), decoded);
        Assert.DoesNotContain('\uFFFD', decoded);
    }

    [Fact]
    public void Command_IsASingleByte()
    {
        Assert.Equal([(byte)ControlMessageType.ExpandNotificationPanel],
            ControlMessageWriter.Command(ControlMessageType.ExpandNotificationPanel));
        Assert.Equal([(byte)ControlMessageType.ExpandSettingsPanel],
            ControlMessageWriter.Command(ControlMessageType.ExpandSettingsPanel));
        Assert.Equal([(byte)ControlMessageType.CollapsePanels],
            ControlMessageWriter.Command(ControlMessageType.CollapsePanels));
        Assert.Equal([(byte)ControlMessageType.RotateDevice],
            ControlMessageWriter.Command(ControlMessageType.RotateDevice));
        Assert.Equal([(byte)ControlMessageType.OpenHardKeyboardSettings],
            ControlMessageWriter.Command(ControlMessageType.OpenHardKeyboardSettings));
    }

    [Fact]
    public void BackOrScreenOn_MatchesScrcpyGoldenBytes()
    {
        Assert.Equal([0x04, 0x00], ControlMessageWriter.BackOrScreenOn(KeyEventAction.Down));
        Assert.Equal([0x04, 0x01], ControlMessageWriter.BackOrScreenOn(KeyEventAction.Up));
    }

    [Fact]
    public void Scroll_OneNotchIsOneSixteenthOfTheRange()
    {
        var message = ControlMessageWriter.Scroll(0, 0, 1080, 1920, hscroll: 0, vscroll: 1);

        // 1 / 16 * 32768 = 2048 = 0x0800.
        Assert.Equal(0x08, message[15]);
        Assert.Equal(0x00, message[16]);
    }

    [Fact]
    public void UhidCreate_MatchesScrcpyGoldenBytes()
    {
        byte[] descriptor = [0x05, 0x0D, 0x09, 0x04, 0xA1, 0x01];
        var actual = ControlMessageWriter.UhidCreate(
            id: 0x0001,
            vendorId: 0x1234,
            productId: 0x5678,
            name: "Joruvo Touch",
            descriptor: descriptor);

        byte[] expected =
        [
            0x0C, // UHID_CREATE
            0x00, 0x01, // id
            0x12, 0x34, // vendor id
            0x56, 0x78, // product id
            0x0C, // name length = 12
            (byte)'J', (byte)'o', (byte)'r', (byte)'u', (byte)'v', (byte)'o', (byte)' ',
            (byte)'T', (byte)'o', (byte)'u', (byte)'c', (byte)'h',
            0x00, 0x06, // descriptor size
            0x05, 0x0D, 0x09, 0x04, 0xA1, 0x01,
        ];

        Assert.Equal(10 + 12 + 6, actual.Length);
        Assert.Equal(expected, actual);
        Assert.Equal(12, actual[7]);
        Assert.Equal(6, BinaryPrimitives.ReadUInt16BigEndian(actual.AsSpan(8 + 12)));
    }

    [Fact]
    public void UhidCreate_EmptyNameWritesZeroLength()
    {
        var actual = ControlMessageWriter.UhidCreate(
            id: 0x0102,
            vendorId: 0,
            productId: 0,
            name: string.Empty,
            descriptor: [0xAA, 0xBB]);

        Assert.Equal(10 + 2, actual.Length);
        Assert.Equal(0, actual[7]);
        Assert.Equal(2, BinaryPrimitives.ReadUInt16BigEndian(actual.AsSpan(8)));
        Assert.Equal([0xAA, 0xBB], actual[10..]);
    }

    [Fact]
    public void UhidCreate_TruncatesNameAtUtf8Boundary()
    {
        // 126 ASCII bytes + a 3-byte CJK char: the char does not fit into the 127-byte field.
        var name = new string('a', 126) + "中";
        var actual = ControlMessageWriter.UhidCreate(1, 0, 0, name, []);

        Assert.Equal(10 + 126, actual.Length);
        Assert.Equal(126, actual[7]);
        var decoded = System.Text.Encoding.UTF8.GetString(actual, 8, actual[7]);
        Assert.Equal(new string('a', 126), decoded);
        Assert.DoesNotContain('\uFFFD', decoded);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(actual.AsSpan(8 + 126)));

        // Plain ASCII is cut to exactly 127 bytes.
        var ascii = ControlMessageWriter.UhidCreate(1, 0, 0, new string('b', 200), []);
        Assert.Equal(10 + ScrcpyProtocol.UhidMaxNameLength, ascii.Length);
        Assert.Equal(ScrcpyProtocol.UhidMaxNameLength, ascii[7]);
        Assert.Equal(127, ascii[7]);
    }

    [Fact]
    public void UhidCreate_DescriptorSizeBoundaries()
    {
        var descriptor = new byte[ScrcpyProtocol.UhidMaxDescriptorSize];
        for (var i = 0; i < descriptor.Length; i++)
        {
            descriptor[i] = (byte)i;
        }

        var actual = ControlMessageWriter.UhidCreate(1, 0, 0, "n", descriptor);
        Assert.Equal(10 + 1 + ScrcpyProtocol.UhidMaxDescriptorSize, actual.Length);
        Assert.Equal(1, actual[7]);
        Assert.Equal(
            ScrcpyProtocol.UhidMaxDescriptorSize,
            BinaryPrimitives.ReadUInt16BigEndian(actual.AsSpan(9)));
        Assert.Equal(descriptor, actual[(10 + 1)..]);

        var overLimit = new byte[ScrcpyProtocol.UhidMaxDescriptorSize + 1];
        Assert.Throws<ArgumentOutOfRangeException>(
            () => ControlMessageWriter.UhidCreate(1, 0, 0, "n", overLimit));
    }

    [Fact]
    public void UhidInput_MatchesScrcpyGoldenBytes()
    {
        byte[] data = [0x01, 0x02, 0x03, 0x7F, 0x80, 0xFF];
        var actual = ControlMessageWriter.UhidInput(id: 0x0102, data: data);

        byte[] expected =
        [
            0x0D, // UHID_INPUT
            0x01, 0x02, // id
            0x00, 0x06, // size
            0x01, 0x02, 0x03, 0x7F, 0x80, 0xFF,
        ];

        Assert.Equal(5 + 6, actual.Length);
        Assert.Equal(expected, actual);
        Assert.Equal(6, BinaryPrimitives.ReadUInt16BigEndian(actual.AsSpan(3)));
    }

    [Fact]
    public void UhidInput_ReportSizeBoundaries()
    {
        var empty = ControlMessageWriter.UhidInput(1, []);
        Assert.Equal(5, empty.Length);
        Assert.Equal(0, BinaryPrimitives.ReadUInt16BigEndian(empty.AsSpan(3)));

        // 61 bytes is a typical HID touchscreen report.
        var typical = ControlMessageWriter.UhidInput(1, new byte[61]);
        Assert.Equal(5 + 61, typical.Length);
        Assert.Equal(61, BinaryPrimitives.ReadUInt16BigEndian(typical.AsSpan(3)));

        var max = ControlMessageWriter.UhidInput(1, new byte[ScrcpyProtocol.UhidMaxReportSize]);
        Assert.Equal(5 + ScrcpyProtocol.UhidMaxReportSize, max.Length);
        Assert.Equal(
            ScrcpyProtocol.UhidMaxReportSize,
            BinaryPrimitives.ReadUInt16BigEndian(max.AsSpan(3)));

        var overLimit = new byte[ScrcpyProtocol.UhidMaxReportSize + 1];
        Assert.Throws<ArgumentOutOfRangeException>(() => ControlMessageWriter.UhidInput(1, overLimit));
    }

    [Fact]
    public void UhidDestroy_MatchesScrcpyGoldenBytes()
    {
        var actual = ControlMessageWriter.UhidDestroy(0x1234);

        Assert.Equal(3, actual.Length);
        Assert.Equal([(byte)ControlMessageType.UhidDestroy, 0x12, 0x34], actual);
    }
}
