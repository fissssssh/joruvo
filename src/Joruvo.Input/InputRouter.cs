using Joruvo.Core.Protocol;

namespace Joruvo.Input;

public enum PointerButton
{
    Left,
    Right,
    Middle,
    X1,
    X2,
}

/// <summary>
/// Selects which event kinds may still be injected by the native router when the keymap does not
/// consume them. Direct input permits every kind; an active keymap narrows the fallback to
/// <see cref="LeftButtonAndWheel"/> so native BACK/HOME, side buttons and keyboard cannot bypass
/// the profile.
/// </summary>
[Flags]
public enum NativeInputKinds
{
    None = 0,

    /// <summary>Left-button touch down/move/up (click, long press, drag).</summary>
    LeftButton = 1 << 0,

    /// <summary>Right-button BACK.</summary>
    RightButton = 1 << 1,

    /// <summary>Middle-button HOME.</summary>
    MiddleButton = 1 << 2,

    /// <summary>X1/X2 (APP_SWITCH / notification panel).</summary>
    SideButtons = 1 << 3,

    /// <summary>Wheel scrolling.</summary>
    Wheel = 1 << 4,

    /// <summary>Keyboard key injection.</summary>
    Keyboard = 1 << 5,

    /// <summary>Direct control: every native input kind falls back to the router.</summary>
    All = LeftButton | RightButton | MiddleButton | SideButtons | Wheel | Keyboard,

    /// <summary>Only the left button and wheel scrolling still inject natively (keymap mode).</summary>
    LeftButtonAndWheel = LeftButton | Wheel,
}

/// <summary>Runtime behavior of <see cref="InputRouter"/>, updated live from the settings page.</summary>
public sealed class InputRouterOptions
{
    /// <summary>Movement below this distance is a click, not a drag.</summary>
    public double DragThresholdPixels { get; set; } = 3;

    /// <summary>Minimum interval between synthetic drag MOVE events.</summary>
    public int MoveThrottleMs { get; set; } = 8;

    /// <summary>
    /// Native injection scope. Direct input uses <see cref="NativeInputKinds.All"/>; the keymap
    /// layer narrows it to <see cref="NativeInputKinds.LeftButtonAndWheel"/> so right/middle/side
    /// buttons and keyboard cannot bypass an active profile.
    /// </summary>
    public NativeInputKinds NativeFallback { get; set; } = NativeInputKinds.All;
}

/// <summary>
/// Turns native input into scrcpy control messages: tap/long-press/drag semantics for the left
/// button, wheel, the other system buttons and keyboard injection when the keymap declines an
/// event. The mirror window switches <see cref="InputRouterOptions.NativeFallback"/> between
/// direct control and keymap mode.
/// </summary>
public sealed class InputRouter
{
    private readonly IInputSink _sink;
    private readonly Func<long> _clock;
    private readonly Dictionary<int, PressedKey> _pressedKeys = new();

    /// <summary>Keys whose copy/cut request was sent as a clipboard command, not a key event.</summary>
    private readonly HashSet<int> _clipboardKeys = new();

    private PixelSize _frame;
    private bool _leftDown;
    private bool _dragging;
    private int _downX;
    private int _downY;
    private int _lastX;
    private int _lastY;
    private long _lastMoveMs = long.MinValue;
    private int _pendingX;
    private int _pendingY;
    private bool _movePending;

    public InputRouter(IInputSink sink, InputRouterOptions? options = null, Func<long>? clock = null)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        Options = options ?? new InputRouterOptions();
        _clock = clock ?? (() => Environment.TickCount64);
    }

    public InputRouterOptions Options { get; }

    /// <summary>Current video frame size in device pixels; (0,0) before the first frame.</summary>
    public PixelSize FrameSize => _frame;

    public bool IsLeftDown => _leftDown;

    public void SetFrameSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The video frame size must be positive.");
        }

        if (_leftDown)
        {
            // A rotation/resize while pressing would leave a pointer at stale coordinates.
            ReleaseAll();
        }

        _frame = new PixelSize(width, height);
        _lastX = width / 2;
        _lastY = height / 2;
    }

    /// <summary>Left/right/system button pressed at a frame coordinate.</summary>
    public bool Down(PointerButton button, int x, int y)
    {
        if (!_frame.IsValid)
        {
            return false;
        }

        (x, y) = Clamp(x, y);
        switch (button)
        {
            case PointerButton.Left:
                if (!Allows(NativeInputKinds.LeftButton) || _leftDown)
                {
                    return false;
                }

                _leftDown = true;
                _dragging = false;
                _downX = _lastX = x;
                _downY = _lastY = y;
                _lastMoveMs = _clock();
                _movePending = false;
                _sink.Touch(
                    MotionAction.Down,
                    ScrcpyProtocol.PointerIdMouse,
                    x,
                    y,
                    _frame.Width,
                    _frame.Height,
                    MotionButton.Primary,
                    MotionButton.Primary,
                    droppable: false);
                return true;

            case PointerButton.Right:
                if (!Allows(NativeInputKinds.RightButton))
                {
                    return false;
                }

                Back();
                return true;

            case PointerButton.Middle:
                if (!Allows(NativeInputKinds.MiddleButton))
                {
                    return false;
                }

                Tap(AndroidKeyCode.Home);
                return true;

            case PointerButton.X1:
                if (!Allows(NativeInputKinds.SideButtons))
                {
                    return false;
                }

                Tap(AndroidKeyCode.AppSwitch);
                return true;

            case PointerButton.X2:
                if (!Allows(NativeInputKinds.SideButtons))
                {
                    return false;
                }

                _sink.Command(ControlMessageType.ExpandNotificationPanel);
                return true;

            default:
                return false;
        }
    }

    public bool Move(int x, int y)
    {
        if (!_frame.IsValid)
        {
            return false;
        }

        (x, y) = Clamp(x, y);
        if (!_leftDown)
        {
            _lastX = x;
            _lastY = y;
            return false;
        }

        if (!_dragging)
        {
            var dx = x - _downX;
            var dy = y - _downY;
            if (dx * dx + dy * dy < Options.DragThresholdPixels * Options.DragThresholdPixels)
            {
                // Still within the touch slop: consume the move, do not inject it as a drag yet.
                return true;
            }

            // Past the touch slop: this is a drag, not a tap. Send the current point immediately.
            _dragging = true;
            SendMove(x, y);
            return true;
        }

        var now = _clock();
        if (_lastMoveMs == long.MinValue || now - _lastMoveMs >= Options.MoveThrottleMs)
        {
            SendMove(x, y);
        }
        else
        {
            // Keep only the latest position; it is flushed by Flush() or the UP event.
            _pendingX = x;
            _pendingY = y;
            _movePending = true;
        }

        return true;
    }

    public bool Up(PointerButton button, int x, int y)
    {
        if (button == PointerButton.Left)
        {
            if (!_leftDown)
            {
                return false;
            }

            (x, y) = Clamp(x, y);
            if (_dragging)
            {
                if (_movePending || x != _lastX || y != _lastY)
                {
                    SendMove(x, y);
                }

                _sink.Touch(
                    MotionAction.Up,
                    ScrcpyProtocol.PointerIdMouse,
                    x,
                    y,
                    _frame.Width,
                    _frame.Height,
                    MotionButton.None,
                    MotionButton.Primary,
                    droppable: false);
            }
            else
            {
                // A click must not drift to the release position.
                _sink.Touch(
                    MotionAction.Up,
                    ScrcpyProtocol.PointerIdMouse,
                    _downX,
                    _downY,
                    _frame.Width,
                    _frame.Height,
                    MotionButton.None,
                    MotionButton.Primary,
                    droppable: false);
            }

            _leftDown = false;
            _dragging = false;
            _movePending = false;
            _lastX = x;
            _lastY = y;
            return true;
        }

        // System buttons are taps sent on DOWN; consume their UP so the host does not handle it.
        return button switch
        {
            PointerButton.Right => Allows(NativeInputKinds.RightButton),
            PointerButton.Middle => Allows(NativeInputKinds.MiddleButton),
            PointerButton.X1 or PointerButton.X2 => Allows(NativeInputKinds.SideButtons),
            _ => false,
        };
    }

    /// <summary>Mouse wheel movement; one notch is one scrcpy scroll unit (positive = up).</summary>
    public bool Wheel(double notches, int x, int y)
    {
        if (!Allows(NativeInputKinds.Wheel) || !_frame.IsValid || notches == 0)
        {
            return false;
        }

        (x, y) = Clamp(x, y);
        var value = (float)Math.Clamp(notches, -16, 16);
        _sink.Scroll(x, y, _frame.Width, _frame.Height, 0, value);
        return true;
    }

    /// <summary>Fallback flush for buffered drag movement.</summary>
    public void Flush()
    {
        if (_leftDown && _dragging && _movePending)
        {
            SendMove(_pendingX, _pendingY);
        }
    }

    public bool KeyDown(int virtualKey, MetaState metaState)
    {
        if (!Allows(NativeInputKinds.Keyboard))
        {
            return false;
        }

        if (IsClipboardShortcut(virtualKey, metaState))
        {
            if (_clipboardKeys.Add(virtualKey))
            {
                _sink.GetClipboard(virtualKey == VirtualKeys.C ? CopyKey.Copy : CopyKey.Cut);
            }

            return true;
        }

        if (!AndroidKeyMap.TryGetKeyCode(virtualKey, out var keyCode))
        {
            return false;
        }

        if (_pressedKeys.TryGetValue(virtualKey, out var pressed))
        {
            pressed = pressed with { Repeat = pressed.Repeat + 1 };
            _pressedKeys[virtualKey] = pressed;
        }
        else
        {
            _pressedKeys[virtualKey] = new PressedKey(keyCode, 0, metaState);
        }

        _sink.Key(KeyEventAction.Down, keyCode, _pressedKeys[virtualKey].Repeat, metaState);
        return true;
    }

    public bool KeyUp(int virtualKey, MetaState metaState)
    {
        if (_clipboardKeys.Remove(virtualKey))
        {
            // Copy/cut was sent as a clipboard command; do not leak an orphan key-up.
            return true;
        }

        if (!Allows(NativeInputKinds.Keyboard) || !AndroidKeyMap.TryGetKeyCode(virtualKey, out var keyCode))
        {
            return false;
        }

        _pressedKeys.Remove(virtualKey);
        _sink.Key(KeyEventAction.Up, keyCode, 0, metaState);
        return true;
    }

    /// <summary>Releases every held pointer/key. Used on focus loss, overlays and disconnects.</summary>
    public void ReleaseAll()
    {
        if (_leftDown)
        {
            _sink.Touch(
                MotionAction.Up,
                ScrcpyProtocol.PointerIdMouse,
                _lastX,
                _lastY,
                _frame.Width,
                _frame.Height,
                MotionButton.None,
                MotionButton.Primary,
                droppable: false);
            _leftDown = false;
            _dragging = false;
            _movePending = false;
        }

        foreach (var (virtualKey, pressed) in _pressedKeys)
        {
            _ = virtualKey;
            _sink.Key(KeyEventAction.Up, pressed.KeyCode, 0, pressed.MetaState);
        }

        _pressedKeys.Clear();
        _clipboardKeys.Clear();
    }

    /// <summary>Drops all state without sending anything (the session is already gone).</summary>
    public void Reset()
    {
        _leftDown = false;
        _dragging = false;
        _movePending = false;
        _pressedKeys.Clear();
        _clipboardKeys.Clear();
    }

    public void Tap(int androidKeyCode, MetaState metaState = MetaState.None)
    {
        _sink.Key(KeyEventAction.Down, androidKeyCode, 0, metaState);
        _sink.Key(KeyEventAction.Up, androidKeyCode, 0, metaState);
    }

    public void KeyCommand(ControlMessageType command) => _sink.Command(command);

    public void Back()
    {
        _sink.Back(KeyEventAction.Down);
        _sink.Back(KeyEventAction.Up);
    }

    private void SendMove(int x, int y)
    {
        _lastX = x;
        _lastY = y;
        _lastMoveMs = _clock();
        _movePending = false;
        _sink.Touch(
            MotionAction.Move,
            ScrcpyProtocol.PointerIdMouse,
            x,
            y,
            _frame.Width,
            _frame.Height,
            MotionButton.Primary,
            MotionButton.None,
            droppable: true);
    }

    /// <summary>
    /// Plain Ctrl+C / Ctrl+X is sent as GET_CLIPBOARD(COPY/CUT) so the host receives the selected
    /// text even when clipboard autosync is off. Modified combinations (Ctrl+Shift+C, AltGr, …)
    /// still go through as ordinary key events.
    /// </summary>
    private static bool IsClipboardShortcut(int virtualKey, MetaState metaState)
    {
        if (virtualKey is not (VirtualKeys.C or VirtualKeys.X))
        {
            return false;
        }

        const MetaState blockers = MetaState.ShiftOn | MetaState.AltOn | MetaState.MetaOn;
        return (metaState & MetaState.CtrlOn) != 0 && (metaState & blockers) == 0;
    }

    private bool Allows(NativeInputKinds kind) => (Options.NativeFallback & kind) != 0;

    private (int X, int Y) Clamp(int x, int y)
    {
        return (Math.Clamp(x, 0, _frame.Width - 1), Math.Clamp(y, 0, _frame.Height - 1));
    }

    private readonly record struct PressedKey(int KeyCode, uint Repeat, MetaState MetaState);
}
