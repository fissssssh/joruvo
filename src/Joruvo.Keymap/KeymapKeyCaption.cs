using System.Globalization;
using Joruvo.Input;

namespace Joruvo.Keymap;

/// <summary>
/// Compact key-cap text for the video overlay and the in-place editor. Each mapping point is drawn
/// as a translucent circle whose content is the physical trigger: <c>KeyC</c> becomes <c>C</c>,
/// <c>MouseLeft</c> becomes <c>M1</c> and <c>MouseRight</c> becomes <c>M2</c>. The caption is
/// deliberately short so it stays readable inside a small (24–96 px) circle.
/// </summary>
public static class KeymapKeyCaption
{
    /// <summary>Canonical order used when a joystick is captioned as one string ("WASD").</summary>
    private static readonly string[] DirectionOrder = ["up", "left", "down", "right"];

    /// <summary>Caption for one Windows virtual key (for example 0x43 → "C", 0x70 → "F1").</summary>
    public static string ForVirtualKey(int virtualKey)
    {
        if (virtualKey is >= VirtualKeys.A and <= VirtualKeys.Z)
        {
            return ((char)('A' + virtualKey - VirtualKeys.A)).ToString();
        }

        if (virtualKey is >= VirtualKeys.Digit0 and <= VirtualKeys.Digit9)
        {
            return ((char)('0' + virtualKey - VirtualKeys.Digit0)).ToString();
        }

        if (virtualKey is >= VirtualKeys.F1 and <= 0x87) // VK_F1 … VK_F24
        {
            return "F" + (virtualKey - VirtualKeys.F1 + 1).ToString(CultureInfo.InvariantCulture);
        }

        if (virtualKey is >= VirtualKeys.Numpad0 and <= VirtualKeys.Numpad9)
        {
            return "N" + (virtualKey - VirtualKeys.Numpad0).ToString(CultureInfo.InvariantCulture);
        }

        return virtualKey switch
        {
            VirtualKeys.Back => "Back",
            VirtualKeys.Tab => "Tab",
            VirtualKeys.Enter => "Enter",
            VirtualKeys.Shift => "Shift",
            VirtualKeys.LeftShift => "LShift",
            VirtualKeys.RightShift => "RShift",
            VirtualKeys.Control => "Ctrl",
            VirtualKeys.LeftControl => "LCtrl",
            VirtualKeys.RightControl => "RCtrl",
            VirtualKeys.Alt => "Alt",
            VirtualKeys.LeftAlt => "LAlt",
            VirtualKeys.RightAlt => "RAlt",
            VirtualKeys.LeftWin => "LWin",
            VirtualKeys.RightWin => "RWin",
            VirtualKeys.Escape => "Esc",
            VirtualKeys.Space => "Space",
            VirtualKeys.PageUp => "PgUp",
            VirtualKeys.PageDown => "PgDn",
            VirtualKeys.End => "End",
            VirtualKeys.Home => "Home",
            VirtualKeys.Left => "←",
            VirtualKeys.Up => "↑",
            VirtualKeys.Right => "→",
            VirtualKeys.Down => "↓",
            VirtualKeys.PrintScreen => "PrtSc",
            VirtualKeys.Insert => "Ins",
            VirtualKeys.Delete => "Del",
            VirtualKeys.CapsLock => "Caps",
            VirtualKeys.NumLock => "Num",
            VirtualKeys.ScrollLock => "ScrLk",
            VirtualKeys.Pause => "Pause",
            VirtualKeys.Multiply => "*",
            VirtualKeys.Add => "+",
            VirtualKeys.Subtract => "-",
            VirtualKeys.Decimal => ".",
            VirtualKeys.Divide => "/",
            VirtualKeys.Semicolon => ";",
            VirtualKeys.Plus => "+",
            VirtualKeys.Comma => ",",
            VirtualKeys.Minus => "-",
            VirtualKeys.Period => ".",
            VirtualKeys.Slash => "/",
            VirtualKeys.Grave => "`",
            VirtualKeys.LeftBracket => "[",
            VirtualKeys.Backslash => "\\",
            VirtualKeys.RightBracket => "]",
            VirtualKeys.Apostrophe => "'",
            VirtualKeys.MediaNext => "Next",
            VirtualKeys.MediaPrevious => "Prev",
            VirtualKeys.MediaStop => "Stop",
            VirtualKeys.MediaPlayPause => "Play",
            _ => "0x" + virtualKey.ToString("X2", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>Caption for a mouse trigger: left/right/middle/X1/X2 → M1…M5.</summary>
    public static string ForMouseButton(PointerButton button) => button switch
    {
        PointerButton.Left => "M1",
        PointerButton.Right => "M2",
        PointerButton.Middle => "M3",
        PointerButton.X1 => "M4",
        PointerButton.X2 => "M5",
        _ => "M?",
    };

    /// <summary>
    /// Caption for a unified trigger name (<c>KeyC</c>, <c>C</c>, <c>MouseLeft</c>, <c>VK:0x43</c>).
    /// Unknown names are returned trimmed so hand-written aliases still show up.
    /// </summary>
    public static string ForTrigger(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        return KeymapNames.TryParseKeyCode(name, out var virtualKey, out var mouseButton)
            ? mouseButton is { } button ? ForMouseButton(button) : ForVirtualKey(virtualKey)
            : name.Trim();
    }

    /// <summary>Caption for a raw keymap binding (used by the in-place editor before compilation).</summary>
    public static string ForBinding(KeymapBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (binding.Directions is { Count: > 0 } directions)
        {
            var labels = new List<string>();
            foreach (var direction in DirectionOrder)
            {
                var pair = directions.FirstOrDefault(item =>
                    string.Equals(item.Key, direction, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(pair.Value))
                {
                    labels.Add(ForTrigger(pair.Value));
                }
            }

            if (labels.Count == 0)
            {
                labels.AddRange(directions.Values.Select(ForTrigger));
            }

            return Join(labels, string.Empty);
        }

        var triggers = new List<string>();
        if (!string.IsNullOrWhiteSpace(binding.Key))
        {
            triggers.Add(ForTrigger(binding.Key));
        }

        if (binding.Keys is { Count: > 0 } keys)
        {
            triggers.AddRange(keys.Select(ForTrigger));
        }

        return Join(triggers, "/");
    }

    /// <summary>Caption for a compiled binding (used by the live overlay).</summary>
    public static string ForCompiledBinding(CompiledBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);

        if (binding.Action.Kind == KeymapActionKind.Joystick &&
            binding.Action.Directions.Count > 0)
        {
            var byDirection = new Dictionary<JoystickDirection, int>();
            foreach (var (virtualKey, direction) in binding.Action.Directions)
            {
                byDirection.TryAdd(direction, virtualKey);
            }

            var ordered = new List<string>();
            foreach (var direction in new[]
                     {
                         JoystickDirection.Up,
                         JoystickDirection.Left,
                         JoystickDirection.Down,
                         JoystickDirection.Right,
                     })
            {
                if (byDirection.TryGetValue(direction, out var virtualKey))
                {
                    ordered.Add(ForVirtualKey(virtualKey));
                }
            }

            if (ordered.Count > 0)
            {
                return Join(ordered, string.Empty);
            }
        }

        var labels = new List<string>();
        if (binding.MouseButton is { } mouseButton)
        {
            labels.Add(ForMouseButton(mouseButton));
        }

        foreach (var virtualKey in binding.VirtualKeys)
        {
            if (virtualKey != 0)
            {
                labels.Add(ForVirtualKey(virtualKey));
            }
        }

        if (labels.Count == 0)
        {
            foreach (var piece in binding.KeyName.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                labels.Add(ForTrigger(piece));
            }
        }

        return Join(labels, "/");
    }

    private static string Join(IEnumerable<string> labels, string separator)
    {
        var distinct = labels
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return distinct.Count switch
        {
            0 => "?",
            1 => distinct[0],
            _ => string.Join(separator, distinct),
        };
    }
}
