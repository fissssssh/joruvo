using Joruvo.Core.Protocol;

namespace Joruvo.Input;

/// <summary>
/// The scrcpy control messages the input layer needs. Implemented by
/// <see cref="ControlChannelSink"/> for a live session and by fakes in tests.
/// </summary>
public interface IInputSink
{
    void Touch(
        MotionAction action,
        long pointerId,
        int x,
        int y,
        int frameWidth,
        int frameHeight,
        MotionButton buttons,
        MotionButton actionButton,
        bool droppable);

    void Key(KeyEventAction action, int androidKeyCode, uint repeat, MetaState metaState);

    void Scroll(int x, int y, int frameWidth, int frameHeight, float horizontal, float vertical);

    /// <summary>BACK pressed or released (the server may turn the screen on instead).</summary>
    void Back(KeyEventAction action);

    void Command(ControlMessageType command);

    void SetDisplayPower(bool on);

    void SetClipboard(ulong sequence, bool paste, string text);
}
