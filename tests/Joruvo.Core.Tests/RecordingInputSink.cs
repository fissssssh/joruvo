using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Core.Tests;

/// <summary>Records the control messages an <see cref="InputRouter"/> would send.</summary>
internal sealed class RecordingInputSink : IInputSink, IClipboardSink
{
    public List<string> Events { get; } = [];

    public List<(ulong Sequence, bool Paste, string Text)> Clipboards { get; } = [];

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
        Events.Add(
            $"touch {action} {pointerId} {x},{y} {frameWidth}x{frameHeight} " +
            $"buttons={buttons} action={actionButton} drop={droppable}");
    }

    public void Key(KeyEventAction action, int androidKeyCode, uint repeat, MetaState metaState)
    {
        Events.Add($"key {action} {androidKeyCode} repeat={repeat} meta={(uint)metaState}");
    }

    public void Scroll(int x, int y, int frameWidth, int frameHeight, float horizontal, float vertical)
    {
        Events.Add($"scroll {x},{y} {frameWidth}x{frameHeight} h={horizontal} v={vertical}");
    }

    public void Back(KeyEventAction action)
    {
        Events.Add($"back {action}");
    }

    public void GetClipboard(CopyKey copyKey)
    {
        Events.Add($"get-clipboard {copyKey}");
    }

    public void Command(ControlMessageType command)
    {
        Events.Add($"command {command}");
    }

    public void SetDisplayPower(bool on)
    {
        Events.Add($"display-power {on}");
    }

    public void SetClipboard(ulong sequence, bool paste, string text)
    {
        Clipboards.Add((sequence, paste, text));
        Events.Add($"clipboard {sequence} paste={paste} \"{text}\"");
    }
}
