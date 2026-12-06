namespace Joruvo.Keymap;

/// <summary>Keyboard modifiers tracked for <c>when</c> conditions.</summary>
[Flags]
public enum KeymapModifiers
{
    None = 0,
    Shift = 1,
    Control = 2,
    Alt = 4,
    Windows = 8,
}
