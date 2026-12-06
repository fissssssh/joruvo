using Joruvo.Core.Protocol;

namespace Joruvo.Input;

/// <summary>Windows virtual-key codes used by the WPF input path (a small, dependency-free subset).</summary>
public static class VirtualKeys
{
    public const int Back = 0x08;
    public const int Tab = 0x09;
    public const int Enter = 0x0D;
    public const int Shift = 0x10;
    public const int Control = 0x11;
    public const int Alt = 0x12;
    public const int Pause = 0x13;
    public const int CapsLock = 0x14;
    public const int Escape = 0x1B;
    public const int Space = 0x20;
    public const int PageUp = 0x21;
    public const int PageDown = 0x22;
    public const int End = 0x23;
    public const int Home = 0x24;
    public const int Left = 0x25;
    public const int Up = 0x26;
    public const int Right = 0x27;
    public const int Down = 0x28;
    public const int PrintScreen = 0x2C;
    public const int Insert = 0x2D;
    public const int Delete = 0x2E;
    public const int Digit0 = 0x30;
    public const int Digit9 = 0x39;
    public const int A = 0x41;
    public const int C = 0x43;
    public const int V = 0x56;
    public const int W = 0x57;
    public const int X = 0x58;
    public const int Z = 0x5A;
    public const int LeftWin = 0x5B;
    public const int RightWin = 0x5C;
    public const int Numpad0 = 0x60;
    public const int Numpad9 = 0x69;
    public const int Multiply = 0x6A;
    public const int Add = 0x6B;
    public const int Subtract = 0x6D;
    public const int Decimal = 0x6E;
    public const int Divide = 0x6F;
    public const int F1 = 0x70;
    public const int F12 = 0x7B;
    public const int NumLock = 0x90;
    public const int ScrollLock = 0x91;
    public const int LeftShift = 0xA0;
    public const int RightShift = 0xA1;
    public const int LeftControl = 0xA2;
    public const int RightControl = 0xA3;
    public const int LeftAlt = 0xA4;
    public const int RightAlt = 0xA5;
    public const int Semicolon = 0xBA;
    public const int Plus = 0xBB;
    public const int Comma = 0xBC;
    public const int Minus = 0xBD;
    public const int Period = 0xBE;
    public const int Slash = 0xBF;
    public const int Grave = 0xC0;
    public const int LeftBracket = 0xDB;
    public const int Backslash = 0xDC;
    public const int RightBracket = 0xDD;
    public const int Apostrophe = 0xDE;
    public const int MediaNext = 0xB0;
    public const int MediaPrevious = 0xB1;
    public const int MediaStop = 0xB2;
    public const int MediaPlayPause = 0xB3;
}

/// <summary>
/// Maps Windows virtual keys to Android key codes and builds the meta-state for modifiers.
/// Layout-dependent printable characters (punctuation) intentionally map to the key code of the
/// US position and rely on the device keyboard map + meta state.
/// </summary>
public static class AndroidKeyMap
{
    public static bool IsModifier(int virtualKey)
    {
        return virtualKey is VirtualKeys.Shift or VirtualKeys.Control or VirtualKeys.Alt or
               VirtualKeys.LeftShift or VirtualKeys.RightShift or
               VirtualKeys.LeftControl or VirtualKeys.RightControl or
               VirtualKeys.LeftAlt or VirtualKeys.RightAlt or
               VirtualKeys.LeftWin or VirtualKeys.RightWin;
    }

    /// <summary>Converts WPF modifier state to Android meta state (generic + left bits).</summary>
    public static MetaState MetaFromModifiers(bool shift, bool control, bool alt, bool windows)
    {
        var meta = MetaState.None;
        if (shift)
        {
            meta |= MetaState.ShiftOn | MetaState.ShiftLeftOn;
        }

        if (control)
        {
            meta |= MetaState.CtrlOn | MetaState.CtrlLeftOn;
        }

        if (alt)
        {
            meta |= MetaState.AltOn | MetaState.AltLeftOn;
        }

        if (windows)
        {
            meta |= MetaState.MetaOn | MetaState.MetaLeftOn;
        }

        return meta;
    }

    public static bool TryGetKeyCode(int virtualKey, out int androidKeyCode)
    {
        androidKeyCode = virtualKey switch
        {
            VirtualKeys.Back => AndroidKeyCode.Del,
            VirtualKeys.Tab => AndroidKeyCode.Tab,
            VirtualKeys.Enter => AndroidKeyCode.Enter,
            VirtualKeys.Shift or VirtualKeys.LeftShift => AndroidKeyCode.ShiftLeft,
            VirtualKeys.RightShift => AndroidKeyCode.ShiftRight,
            VirtualKeys.Control or VirtualKeys.LeftControl => AndroidKeyCode.CtrlLeft,
            VirtualKeys.RightControl => AndroidKeyCode.CtrlRight,
            VirtualKeys.Alt or VirtualKeys.LeftAlt => AndroidKeyCode.AltLeft,
            VirtualKeys.RightAlt => AndroidKeyCode.AltRight,
            VirtualKeys.LeftWin => AndroidKeyCode.MetaLeft,
            VirtualKeys.RightWin => AndroidKeyCode.MetaRight,
            VirtualKeys.CapsLock => AndroidKeyCode.CapsLock,
            VirtualKeys.Escape => AndroidKeyCode.Escape,
            VirtualKeys.Space => AndroidKeyCode.Space,
            VirtualKeys.PageUp => AndroidKeyCode.PageUp,
            VirtualKeys.PageDown => AndroidKeyCode.PageDown,
            VirtualKeys.End => AndroidKeyCode.MoveEnd,
            VirtualKeys.Home => AndroidKeyCode.MoveHome,
            VirtualKeys.Left => AndroidKeyCode.DpadLeft,
            VirtualKeys.Up => AndroidKeyCode.DpadUp,
            VirtualKeys.Right => AndroidKeyCode.DpadRight,
            VirtualKeys.Down => AndroidKeyCode.DpadDown,
            VirtualKeys.Insert => AndroidKeyCode.Insert,
            VirtualKeys.Delete => AndroidKeyCode.ForwardDel,
            VirtualKeys.NumLock => AndroidKeyCode.NumLock,
            VirtualKeys.ScrollLock => AndroidKeyCode.ScrollLock,
            VirtualKeys.Semicolon => AndroidKeyCode.Semicolon,
            VirtualKeys.Plus => AndroidKeyCode.EqualsKey,
            VirtualKeys.Comma => AndroidKeyCode.Comma,
            VirtualKeys.Minus => AndroidKeyCode.Minus,
            VirtualKeys.Period => AndroidKeyCode.Period,
            VirtualKeys.Slash => AndroidKeyCode.Slash,
            VirtualKeys.Grave => AndroidKeyCode.Grave,
            VirtualKeys.LeftBracket => AndroidKeyCode.LeftBracket,
            VirtualKeys.Backslash => AndroidKeyCode.Backslash,
            VirtualKeys.RightBracket => AndroidKeyCode.RightBracket,
            VirtualKeys.Apostrophe => AndroidKeyCode.Apostrophe,
            VirtualKeys.Multiply => AndroidKeyCode.NumpadMultiply,
            VirtualKeys.Add => AndroidKeyCode.NumpadAdd,
            VirtualKeys.Subtract => AndroidKeyCode.NumpadSubtract,
            VirtualKeys.Decimal => AndroidKeyCode.NumpadDot,
            VirtualKeys.Divide => AndroidKeyCode.NumpadDivide,
            VirtualKeys.MediaNext => AndroidKeyCode.MediaNext,
            VirtualKeys.MediaPrevious => AndroidKeyCode.MediaPrevious,
            VirtualKeys.MediaStop => AndroidKeyCode.MediaStop,
            VirtualKeys.MediaPlayPause => AndroidKeyCode.MediaPlayPause,
            VirtualKeys.PrintScreen => AndroidKeyCode.SysReq,
            _ => -1,
        };

        if (androidKeyCode >= 0)
        {
            return true;
        }

        if (virtualKey is >= VirtualKeys.A and <= VirtualKeys.Z)
        {
            androidKeyCode = AndroidKeyCode.A + (virtualKey - VirtualKeys.A);
            return true;
        }

        if (virtualKey is >= VirtualKeys.Digit0 and <= VirtualKeys.Digit9)
        {
            androidKeyCode = AndroidKeyCode.Digit0 + (virtualKey - VirtualKeys.Digit0);
            return true;
        }

        if (virtualKey is >= VirtualKeys.Numpad0 and <= VirtualKeys.Numpad9)
        {
            androidKeyCode = AndroidKeyCode.Numpad0 + (virtualKey - VirtualKeys.Numpad0);
            return true;
        }

        if (virtualKey is >= VirtualKeys.F1 and <= VirtualKeys.F12)
        {
            androidKeyCode = AndroidKeyCode.F1 + (virtualKey - VirtualKeys.F1);
            return true;
        }

        return false;
    }
}
