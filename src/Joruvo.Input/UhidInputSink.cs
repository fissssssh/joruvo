using Joruvo.Core.Protocol;
using Joruvo.Core.Session;

namespace Joruvo.Input;

/// <summary>
/// Input sink for the "virtual touch screen" injection mode. Touch events go to a
/// <see cref="UhidTouchDevice"/> (which sends UHID_CREATE/INPUT/DESTROY); every other scrcpy
/// control message keeps using the regular control channel, so keyboard, mouse buttons, wheel
/// and clipboard behavior are unchanged.
///
/// The application creates the device after the control channel is usable and destroys it before
/// the channel is released. The class is not thread-safe: use it from the UI thread.
/// </summary>
public sealed class UhidInputSink : IInputSink, IClipboardSink
{
    private readonly IInputSink _fallback;
    private readonly UhidTouchDevice _touch;

    /// <summary>Wraps a live control channel: touch uses UHID, everything else keeps the old path.</summary>
    public UhidInputSink(ControlChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        _fallback = new ControlChannelSink(channel);
        _touch = new UhidTouchDevice(new ControlChannelUhidTransport(channel));
    }

    /// <summary>Test/alternate-transport constructor.</summary>
    public UhidInputSink(IInputSink fallback, UhidTouchDevice touchDevice)
    {
        _fallback = fallback ?? throw new ArgumentNullException(nameof(fallback));
        _touch = touchDevice ?? throw new ArgumentNullException(nameof(touchDevice));
    }

    /// <summary>The underlying device, for state inspection and release helpers.</summary>
    public UhidTouchDevice TouchDevice => _touch;

    public bool IsDeviceCreated => _touch.IsCreated;

    /// <summary>Creates the virtual device on the server; safe to call again (returns false).</summary>
    public bool CreateDevice() => _touch.Create();

    /// <summary>Destroys the virtual device; safe to call again (returns false).</summary>
    public bool DestroyDevice() => _touch.Destroy();

    /// <summary>Lifts all fingers with one full report.</summary>
    public bool ReleaseAll() => _touch.ReleaseAll();

    /// <summary>Passes the current display rotation (0, 90, 180 or 270 degrees) to the device.</summary>
    public void SetDisplayRotation(int rotationDegrees) => _touch.SetDisplayRotation(rotationDegrees);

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
        // UHID reports carry raw contact state; Android button bits do not apply.
        _ = buttons;
        _ = actionButton;
        _touch.Touch(action, pointerId, x, y, frameWidth, frameHeight, droppable);
    }

    public void Key(KeyEventAction action, int androidKeyCode, uint repeat, MetaState metaState)
    {
        _fallback.Key(action, androidKeyCode, repeat, metaState);
    }

    public void Scroll(int x, int y, int frameWidth, int frameHeight, float horizontal, float vertical)
    {
        _fallback.Scroll(x, y, frameWidth, frameHeight, horizontal, vertical);
    }

    public void Back(KeyEventAction action)
    {
        _fallback.Back(action);
    }

    public void GetClipboard(CopyKey copyKey)
    {
        _fallback.GetClipboard(copyKey);
    }

    public void Command(ControlMessageType command)
    {
        _fallback.Command(command);
    }

    public void SetDisplayPower(bool on)
    {
        _fallback.SetDisplayPower(on);
    }

    public void SetClipboard(ulong sequence, bool paste, string text)
    {
        _fallback.SetClipboard(sequence, paste, text);
    }

    /// <summary>
    /// Forwards UHID messages to the control channel. CREATE/DESTROY always use the non-droppable
    /// channel wrappers; input reports are droppable only for MOVE (the device decides).
    /// </summary>
    private sealed class ControlChannelUhidTransport : IUhidTransport
    {
        private readonly ControlChannel _channel;

        public ControlChannelUhidTransport(ControlChannel channel)
        {
            _channel = channel;
        }

        public void Create(
            ushort id,
            ushort vendorId,
            ushort productId,
            string name,
            ReadOnlySpan<byte> descriptor)
        {
            _channel.UhidCreate(id, vendorId, productId, name, descriptor);
        }

        public void SendInput(ushort id, ReadOnlySpan<byte> data, bool droppable)
        {
            if (droppable)
            {
                // ControlChannel.UhidInput is never droppable; a MOVE may be dropped when the
                // control queue backs up, so it goes through Send with the droppable flag.
                _channel.Send(ControlMessageWriter.UhidInput(id, data), droppable: true);
            }
            else
            {
                _channel.UhidInput(id, data);
            }
        }

        public void Destroy(ushort id)
        {
            _channel.UhidDestroy(id);
        }
    }
}
