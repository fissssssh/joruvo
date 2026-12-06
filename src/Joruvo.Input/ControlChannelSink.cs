using Joruvo.Core.Protocol;
using Joruvo.Core.Session;

namespace Joruvo.Input;

/// <summary>Adapts a live <see cref="ControlChannel"/> to <see cref="IInputSink"/> and clipboard I/O.</summary>
public sealed class ControlChannelSink : IInputSink, IClipboardSink
{
    private readonly ControlChannel _channel;

    public ControlChannelSink(ControlChannel channel)
    {
        _channel = channel ?? throw new ArgumentNullException(nameof(channel));
    }

    public void Touch(
        MotionAction action,
        long pointerId,
        int x,
        int y,
        int frameWidth,
        int frameHeight,
        MotionButton buttons,
        MotionButton actionButton,
        bool droppable)
    {
        _channel.Touch(action, pointerId, x, y, frameWidth, frameHeight, 1f, buttons, actionButton, droppable);
    }

    public void Key(KeyEventAction action, int androidKeyCode, uint repeat, MetaState metaState)
    {
        _channel.Key(action, androidKeyCode, repeat, metaState);
    }

    public void Scroll(int x, int y, int frameWidth, int frameHeight, float horizontal, float vertical)
    {
        _channel.Scroll(x, y, frameWidth, frameHeight, horizontal, vertical);
    }

    public void Back(KeyEventAction action)
    {
        _channel.BackOrScreenOn(action);
    }

    public void GetClipboard(CopyKey copyKey)
    {
        _channel.GetClipboard(copyKey);
    }

    public void Command(ControlMessageType command)
    {
        _channel.Command(command);
    }

    public void SetDisplayPower(bool on)
    {
        _channel.SetDisplayPower(on);
    }

    public void SetClipboard(ulong sequence, bool paste, string text)
    {
        _channel.SetClipboard(sequence, paste, text);
    }
}
