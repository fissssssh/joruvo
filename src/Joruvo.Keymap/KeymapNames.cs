using System.Globalization;
using Joruvo.Input;

namespace Joruvo.Keymap;

/// <summary>
/// Windows key names used by keymap bindings. The names follow WPF's <c>Key</c> enum where possible
/// (<c>Space</c>, <c>LeftCtrl</c>, <c>OemSemicolon</c>, …) and additionally accept <c>VK:0x57</c>
/// or <c>0x57</c>. Parsing is case-insensitive and ignores spaces, dashes and underscores.
/// </summary>
public static class KeymapNames
{
    private static readonly Dictionary<string, int> Names = new(StringComparer.OrdinalIgnoreCase);

    static KeymapNames()
    {
        for (var c = 'A'; c <= 'Z'; c++)
        {
            Add(c.ToString(), VirtualKeys.A + (c - 'A'));
        }

        for (var i = 0; i <= 9; i++)
        {
            Add(i.ToString(CultureInfo.InvariantCulture), VirtualKeys.Digit0 + i);
            Add($"Digit{i}", VirtualKeys.Digit0 + i);
            Add($"D{i}", VirtualKeys.Digit0 + i);
        }

        for (var i = 0; i <= 9; i++)
        {
            Add($"Numpad{i}", VirtualKeys.Numpad0 + i);
        }

        for (var i = 1; i <= 24; i++)
        {
            Add($"F{i}", 0x70 + i - 1);
        }

        Add("Backspace", VirtualKeys.Back);
        Add("Back", VirtualKeys.Back);
        Add("Tab", VirtualKeys.Tab);
        Add("Enter", VirtualKeys.Enter);
        Add("Return", VirtualKeys.Enter);
        Add("Shift", VirtualKeys.Shift);
        Add("Ctrl", VirtualKeys.Control);
        Add("Control", VirtualKeys.Control);
        Add("Alt", VirtualKeys.Alt);
        Add("Pause", VirtualKeys.Pause);
        Add("Break", VirtualKeys.Pause);
        Add("CapsLock", VirtualKeys.CapsLock);
        Add("Escape", VirtualKeys.Escape);
        Add("Esc", VirtualKeys.Escape);
        Add("Space", VirtualKeys.Space);
        Add("Spacebar", VirtualKeys.Space);
        Add("PageUp", VirtualKeys.PageUp);
        Add("PageDown", VirtualKeys.PageDown);
        Add("Prior", VirtualKeys.PageUp);
        Add("Next", VirtualKeys.PageDown);
        Add("End", VirtualKeys.End);
        Add("Home", VirtualKeys.Home);
        Add("Left", VirtualKeys.Left);
        Add("Up", VirtualKeys.Up);
        Add("Right", VirtualKeys.Right);
        Add("Down", VirtualKeys.Down);
        Add("ArrowLeft", VirtualKeys.Left);
        Add("ArrowUp", VirtualKeys.Up);
        Add("ArrowRight", VirtualKeys.Right);
        Add("ArrowDown", VirtualKeys.Down);
        Add("PrintScreen", VirtualKeys.PrintScreen);
        Add("Snapshot", VirtualKeys.PrintScreen);
        Add("Insert", VirtualKeys.Insert);
        Add("Ins", VirtualKeys.Insert);
        Add("Delete", VirtualKeys.Delete);
        Add("Del", VirtualKeys.Delete);
        Add("NumLock", VirtualKeys.NumLock);
        Add("ScrollLock", VirtualKeys.ScrollLock);
        Add("Multiply", VirtualKeys.Multiply);
        Add("NumpadMultiply", VirtualKeys.Multiply);
        Add("Add", VirtualKeys.Add);
        Add("NumpadAdd", VirtualKeys.Add);
        Add("Subtract", VirtualKeys.Subtract);
        Add("NumpadSubtract", VirtualKeys.Subtract);
        Add("Decimal", VirtualKeys.Decimal);
        Add("NumpadDecimal", VirtualKeys.Decimal);
        Add("Divide", VirtualKeys.Divide);
        Add("NumpadDivide", VirtualKeys.Divide);

        Add("Semicolon", VirtualKeys.Semicolon);
        Add("OemSemicolon", VirtualKeys.Semicolon);
        Add("Plus", VirtualKeys.Plus);
        Add("OemPlus", VirtualKeys.Plus);
        Add("Comma", VirtualKeys.Comma);
        Add("OemComma", VirtualKeys.Comma);
        Add("Minus", VirtualKeys.Minus);
        Add("OemMinus", VirtualKeys.Minus);
        Add("Period", VirtualKeys.Period);
        Add("OemPeriod", VirtualKeys.Period);
        Add("Slash", VirtualKeys.Slash);
        Add("OemQuestion", VirtualKeys.Slash);
        Add("Grave", VirtualKeys.Grave);
        Add("OemTilde", VirtualKeys.Grave);
        Add("LeftBracket", VirtualKeys.LeftBracket);
        Add("OemOpenBrackets", VirtualKeys.LeftBracket);
        Add("Backslash", VirtualKeys.Backslash);
        Add("OemPipe", VirtualKeys.Backslash);
        Add("OemBackslash", VirtualKeys.Backslash);
        Add("RightBracket", VirtualKeys.RightBracket);
        Add("OemCloseBrackets", VirtualKeys.RightBracket);
        Add("Apostrophe", VirtualKeys.Apostrophe);
        Add("OemQuotes", VirtualKeys.Apostrophe);

        Add("LeftShift", VirtualKeys.LeftShift);
        Add("RightShift", VirtualKeys.RightShift);
        Add("ShiftLeft", VirtualKeys.LeftShift);
        Add("ShiftRight", VirtualKeys.RightShift);
        // Common keyboard-nerd shorthand for the same physical keys.
        Add("LShift", VirtualKeys.LeftShift);
        Add("RShift", VirtualKeys.RightShift);
        Add("LeftCtrl", VirtualKeys.LeftControl);
        Add("LeftControl", VirtualKeys.LeftControl);
        Add("ControlLeft", VirtualKeys.LeftControl);
        Add("RightCtrl", VirtualKeys.RightControl);
        Add("RightControl", VirtualKeys.RightControl);
        Add("ControlRight", VirtualKeys.RightControl);
        Add("LCtrl", VirtualKeys.LeftControl);
        Add("RCtrl", VirtualKeys.RightControl);
        Add("LeftAlt", VirtualKeys.LeftAlt);
        Add("RightAlt", VirtualKeys.RightAlt);
        Add("AltLeft", VirtualKeys.LeftAlt);
        Add("AltRight", VirtualKeys.RightAlt);
        Add("LAlt", VirtualKeys.LeftAlt);
        Add("RAlt", VirtualKeys.RightAlt);
        Add("LeftWin", VirtualKeys.LeftWin);
        Add("RightWin", VirtualKeys.RightWin);
        Add("LWin", VirtualKeys.LeftWin);
        Add("RWin", VirtualKeys.RightWin);
        Add("MetaLeft", VirtualKeys.LeftWin);
        Add("MetaRight", VirtualKeys.RightWin);
        Add("Win", VirtualKeys.LeftWin);
        Add("Windows", VirtualKeys.LeftWin);

        // DOM-style key codes ("KeyW", "Digit1", "ArrowUp", ...).
        for (var c = 'A'; c <= 'Z'; c++)
        {
            Add("Key" + c, VirtualKeys.A + (c - 'A'));
        }

        for (var i = 0; i <= 9; i++)
        {
            Add("Digit" + i.ToString(CultureInfo.InvariantCulture), VirtualKeys.Digit0 + i);
        }

        Add("ArrowUp", VirtualKeys.Up);
        Add("ArrowDown", VirtualKeys.Down);
        Add("ArrowLeft", VirtualKeys.Left);
        Add("ArrowRight", VirtualKeys.Right);
        Add("Backquote", VirtualKeys.Grave);

        Add("MediaNext", VirtualKeys.MediaNext);
        Add("MediaPrevious", VirtualKeys.MediaPrevious);
        Add("MediaStop", VirtualKeys.MediaStop);
        Add("MediaPlayPause", VirtualKeys.MediaPlayPause);
    }

    /// <summary>Parses a binding key name into a Windows virtual-key code.</summary>
    public static bool TryParse(string? name, out int virtualKey)
    {
        virtualKey = 0;
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var text = name.Trim();
        if (text.StartsWith("VK:", StringComparison.OrdinalIgnoreCase))
        {
            text = text[3..];
        }
        else if (text.StartsWith("Key.", StringComparison.OrdinalIgnoreCase))
        {
            text = text[4..];
        }

        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex) &&
            hex is > 0 and <= 0xFF)
        {
            virtualKey = hex;
            return true;
        }

        return Names.TryGetValue(Normalize(text), out virtualKey);
    }

    /// <summary>
    /// Unified trigger code used by M5.1 buttons: keyboard names (<c>KeyW</c>, <c>Space</c>,
    /// <c>VK:0x57</c>) and mouse names (<c>MouseLeft</c>, <c>Mouse4</c>, ...). Exactly one output is set.
    /// </summary>
    public static bool TryParseKeyCode(string? name, out int virtualKey, out PointerButton? mouseButton)
    {
        virtualKey = 0;
        mouseButton = null;
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var text = name.Trim();
        var normalized = Normalize(text).ToLowerInvariant();
        switch (normalized)
        {
            case "mouseleft" or "mouse1" or "lmb":
                mouseButton = PointerButton.Left;
                return true;
            case "mouseright" or "mouse2" or "rmb":
                mouseButton = PointerButton.Right;
                return true;
            case "mousemiddle" or "mouse3" or "mmb":
                mouseButton = PointerButton.Middle;
                return true;
            case "mousex1" or "mouse4" or "mouseback":
                mouseButton = PointerButton.X1;
                return true;
            case "mousex2" or "mouse5" or "mouseforward":
                mouseButton = PointerButton.X2;
                return true;
        }

        return TryParse(text, out virtualKey);
    }

    /// <summary>Best-effort display name for a unified trigger.</summary>
    public static string DescribeKeyCode(int virtualKey, PointerButton? mouseButton)
    {
        return mouseButton is { } button ? "Mouse" + button : Describe(virtualKey);
    }

    /// <summary>
    /// Virtual keys that should match a binding. A generic modifier binding (<c>Ctrl</c>) matches the
    /// left/right variants WPF actually reports; a specific binding only matches that side.
    /// </summary>
    public static int[] MatchingKeys(int virtualKey)
    {
        return virtualKey switch
        {
            VirtualKeys.Shift => [VirtualKeys.Shift, VirtualKeys.LeftShift, VirtualKeys.RightShift],
            VirtualKeys.Control => [VirtualKeys.Control, VirtualKeys.LeftControl, VirtualKeys.RightControl],
            VirtualKeys.Alt => [VirtualKeys.Alt, VirtualKeys.LeftAlt, VirtualKeys.RightAlt],
            _ => [virtualKey],
        };
    }

    /// <summary>Best-effort display name for logs and tests.</summary>
    public static string Describe(int virtualKey)
    {
        if (virtualKey is >= VirtualKeys.A and <= VirtualKeys.Z)
        {
            return ((char)('A' + (virtualKey - VirtualKeys.A))).ToString();
        }

        if (virtualKey is >= VirtualKeys.Digit0 and <= VirtualKeys.Digit9)
        {
            return ((char)('0' + (virtualKey - VirtualKeys.Digit0))).ToString();
        }

        foreach (var (name, code) in Names)
        {
            if (code == virtualKey && name.Length > 1)
            {
                return name;
            }
        }

        return $"VK:0x{virtualKey:X2}";
    }

    private static void Add(string name, int virtualKey)
    {
        Names[Normalize(name)] = virtualKey;
    }

    private static string Normalize(string text)
    {
        Span<char> buffer = stackalloc char[text.Length];
        var length = 0;
        foreach (var c in text)
        {
            if (c is ' ' or '-' or '_')
            {
                continue;
            }

            buffer[length++] = c;
        }

        return new string(buffer[..length]);
    }
}
