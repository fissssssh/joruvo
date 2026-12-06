using Joruvo.Input;
using Joruvo.Keymap;

namespace Joruvo.App;

/// <summary>One selectable trigger key shown in the in-place editor's key dropdowns.</summary>
/// <param name="Name">Canonical name written to the keymap JSON (for example <c>W</c> or <c>MouseLeft</c>).</param>
/// <param name="Label">Friendly label shown in the dropdown list.</param>
/// <param name="Group">Dropdown group (字母/数字/功能键/…).</param>
/// <param name="IsMouse">true for mouse buttons.</param>
public sealed record KeyCatalogEntry(string Name, string Label, string Group, bool IsMouse = false);

/// <summary>
/// Curated key list for the in-place editor (M6.10). Trigger/BoostKey/direction boxes are dropdowns
/// plus a record button, so this list is what "any key on the keyboard or mouse" means in practice.
/// <para>
/// A few keys are <b>reserved</b>: the editor and the mirror window consume them before the keymap
/// ever sees them, so assigning them would create a binding that can never fire:
/// <c>Esc</c> (leave/cancel recording), <c>Delete</c> (delete the selected button), <c>F1</c>/<c>F2</c>/
/// <c>F3</c>/<c>F11</c> (help/log/settings/fullscreen) and the Windows keys (owned by the OS).
/// </para>
/// </summary>
public static class KeyCatalog
{
    public const string MouseGroup = "鼠标";
    public const string FunctionGroup = "功能键";
    public const string CommonGroup = "常用键";
    public const string ModifierGroup = "修饰键";
    public const string ArrowGroup = "方向键";
    public const string SymbolGroup = "符号键";
    public const string NumpadGroup = "小键盘";
    public const string MediaGroup = "媒体键";

    private const int VkF11 = 0x7A;

    private static readonly HashSet<int> ReservedVirtualKeys =
    [
        VirtualKeys.Escape,
        VirtualKeys.Delete,
        VirtualKeys.F1,
        VirtualKeys.F1 + 1, // F2
        VirtualKeys.F1 + 2, // F3
        VkF11,
        VirtualKeys.LeftWin,
        VirtualKeys.RightWin,
    ];

    private static readonly Dictionary<int, string> ReservedReasons = new()
    {
        [VirtualKeys.Escape] = "Esc 用于退出编辑/取消录制",
        [VirtualKeys.Delete] = "Delete 用于删除选中的按钮",
        [VirtualKeys.F1] = "F1 用于打开帮助",
        [VirtualKeys.F1 + 1] = "F2 用于运行日志",
        [VirtualKeys.F1 + 2] = "F3 用于设置",
        [VkF11] = "F11 用于全屏切换",
        [VirtualKeys.LeftWin] = "Windows 键由系统保留",
        [VirtualKeys.RightWin] = "Windows 键由系统保留",
    };

    static KeyCatalog()
    {
        var all = new List<KeyCatalogEntry>(128);

        // Letters and digits use their bare key name ("W", "7"), matching what recording writes.
        for (var c = 'A'; c <= 'Z'; c++)
        {
            Add(all, VirtualKeys.A + (c - 'A'), c.ToString(), "字母");
        }

        for (var i = 0; i <= 9; i++)
        {
            Add(all, VirtualKeys.Digit0 + i, i.ToString(), "数字");
        }

        // F1–F3/F11 are reserved; all other function keys are valid triggers.
        for (var i = 4; i <= 12; i++)
        {
            Add(all, 0x70 + i - 1, $"F{i}", FunctionGroup);
        }

        Add(all, VirtualKeys.Space, "空格 Space", CommonGroup);
        Add(all, VirtualKeys.Tab, "Tab", CommonGroup);
        Add(all, VirtualKeys.Enter, "回车 Enter", CommonGroup);
        Add(all, VirtualKeys.Back, "退格 Backspace", CommonGroup);
        Add(all, VirtualKeys.CapsLock, "大写 CapsLock", CommonGroup);
        Add(all, VirtualKeys.Insert, "插入 Insert", CommonGroup);
        Add(all, VirtualKeys.Home, "Home", CommonGroup);
        Add(all, VirtualKeys.End, "End", CommonGroup);
        Add(all, VirtualKeys.PageUp, "PageUp", CommonGroup);
        Add(all, VirtualKeys.PageDown, "PageDown", CommonGroup);
        Add(all, VirtualKeys.PrintScreen, "PrintScreen", CommonGroup);
        Add(all, VirtualKeys.ScrollLock, "ScrollLock", CommonGroup);
        Add(all, VirtualKeys.Pause, "Pause", CommonGroup);

        Add(all, VirtualKeys.LeftShift, "左 Shift", ModifierGroup);
        Add(all, VirtualKeys.RightShift, "右 Shift", ModifierGroup);
        Add(all, VirtualKeys.LeftControl, "左 Ctrl", ModifierGroup);
        Add(all, VirtualKeys.RightControl, "右 Ctrl", ModifierGroup);
        Add(all, VirtualKeys.LeftAlt, "左 Alt", ModifierGroup);
        Add(all, VirtualKeys.RightAlt, "右 Alt", ModifierGroup);

        Add(all, VirtualKeys.Up, "↑ Up", ArrowGroup);
        Add(all, VirtualKeys.Down, "↓ Down", ArrowGroup);
        Add(all, VirtualKeys.Left, "← Left", ArrowGroup);
        Add(all, VirtualKeys.Right, "→ Right", ArrowGroup);

        Add(all, VirtualKeys.Semicolon, "分号 ;", SymbolGroup);
        Add(all, VirtualKeys.Plus, "等号 =", SymbolGroup);
        Add(all, VirtualKeys.Comma, "逗号 ,", SymbolGroup);
        Add(all, VirtualKeys.Minus, "减号 -", SymbolGroup);
        Add(all, VirtualKeys.Period, "句点 .", SymbolGroup);
        Add(all, VirtualKeys.Slash, "斜杠 /", SymbolGroup);
        Add(all, VirtualKeys.Grave, "反引号 `", SymbolGroup);
        Add(all, VirtualKeys.LeftBracket, "左方括号 [", SymbolGroup);
        Add(all, VirtualKeys.Backslash, "反斜杠 \\", SymbolGroup);
        Add(all, VirtualKeys.RightBracket, "右方括号 ]", SymbolGroup);
        Add(all, VirtualKeys.Apostrophe, "单引号 '", SymbolGroup);

        Add(all, VirtualKeys.NumLock, "NumLock", NumpadGroup);
        for (var i = 0; i <= 9; i++)
        {
            Add(all, VirtualKeys.Numpad0 + i, $"小键盘 {i}", NumpadGroup);
        }

        Add(all, VirtualKeys.Multiply, "小键盘 *", NumpadGroup);
        Add(all, VirtualKeys.Add, "小键盘 +", NumpadGroup);
        Add(all, VirtualKeys.Subtract, "小键盘 -", NumpadGroup);
        Add(all, VirtualKeys.Decimal, "小键盘 .", NumpadGroup);
        Add(all, VirtualKeys.Divide, "小键盘 /", NumpadGroup);

        Add(all, VirtualKeys.MediaPrevious, "媒体上一曲", MediaGroup);
        Add(all, VirtualKeys.MediaNext, "媒体下一曲", MediaGroup);
        Add(all, VirtualKeys.MediaPlayPause, "播放/暂停", MediaGroup);
        Add(all, VirtualKeys.MediaStop, "停止", MediaGroup);

        AddMouse(all, "MouseLeft", "鼠标左键 M1");
        AddMouse(all, "MouseRight", "鼠标右键 M2");
        AddMouse(all, "MouseMiddle", "鼠标中键 M3");
        AddMouse(all, "MouseX1", "鼠标侧键 M4");
        AddMouse(all, "MouseX2", "鼠标侧键 M5");

        All = all;
        Keyboard = all.Where(entry => !entry.IsMouse).ToArray();
        Mouse = all.Where(entry => entry.IsMouse).ToArray();
    }

    /// <summary>Every selectable key (keyboard first, then mouse buttons).</summary>
    public static IReadOnlyList<KeyCatalogEntry> All { get; }

    /// <summary>Keyboard keys only (BoostKey and joystick directions are keyboard-only).</summary>
    public static IReadOnlyList<KeyCatalogEntry> Keyboard { get; }

    /// <summary>Mouse buttons only (trigger box).</summary>
    public static IReadOnlyList<KeyCatalogEntry> Mouse { get; }

    /// <summary>
    /// True when the key is consumed by the editor/mirror window before the keymap can match it.
    /// Unparseable names are not "reserved" — the caller validates them separately.
    /// </summary>
    public static bool IsReserved(string? name)
    {
        if (!KeymapNames.TryParseKeyCode(name, out var virtualKey, out var mouseButton) ||
            mouseButton is not null)
        {
            return false;
        }

        return ReservedVirtualKeys.Contains(virtualKey);
    }

    /// <summary>Human-readable reason for a reserved key, or null when it is selectable.</summary>
    public static string? ReservedReason(string? name)
    {
        if (!KeymapNames.TryParseKeyCode(name, out var virtualKey, out var mouseButton) ||
            mouseButton is not null)
        {
            return null;
        }

        return ReservedReasons.TryGetValue(virtualKey, out var reason) ? reason : null;
    }

    /// <summary>True when the name resolves to a keyboard key (no mouse buttons).</summary>
    public static bool IsKeyboard(string? name) =>
        KeymapNames.TryParseKeyCode(name, out _, out var mouseButton) && mouseButton is null;

    /// <summary>
    /// True when two key names denote the same physical input. Generic modifiers match their
    /// left/right variants (<c>Shift</c> vs <c>LeftShift</c>), mirroring the compiler.
    /// </summary>
    public static bool SameKey(string? first, string? second)
    {
        if (!KeymapNames.TryParseKeyCode(first, out var firstKey, out var firstMouse) ||
            !KeymapNames.TryParseKeyCode(second, out var secondKey, out var secondMouse))
        {
            return false;
        }

        if (firstMouse is not null || secondMouse is not null)
        {
            return firstMouse == secondMouse;
        }

        return KeymapNames.MatchingKeys(firstKey).Intersect(KeymapNames.MatchingKeys(secondKey)).Any();
    }

    private static void Add(List<KeyCatalogEntry> entries, int virtualKey, string label, string group)
    {
        if (ReservedVirtualKeys.Contains(virtualKey))
        {
            return;
        }

        var name = KeymapNames.Describe(virtualKey);
        entries.Add(new KeyCatalogEntry(name, label, group));
    }

    private static void AddMouse(List<KeyCatalogEntry> entries, string name, string label) =>
        entries.Add(new KeyCatalogEntry(name, label, MouseGroup, IsMouse: true));
}
