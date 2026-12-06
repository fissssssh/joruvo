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
}
