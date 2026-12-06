namespace Joruvo.Core.Protocol;

/// <summary>android.view.KeyEvent actions.</summary>
public enum KeyEventAction : byte
{
    Down = 0,
    Up = 1,
    Multi = 2,
}

/// <summary>android.view.KeyEvent meta state bits (subset).</summary>
[Flags]
public enum MetaState : uint
{
    None = 0,
    ShiftOn = 0x1,
    AltOn = 0x2,
    SymOn = 0x4,
    FunctionOn = 0x8,
    AltLeftOn = 0x10,
    AltRightOn = 0x20,
    ShiftLeftOn = 0x40,
    ShiftRightOn = 0x80,
    CtrlOn = 0x1000,
    CtrlLeftOn = 0x2000,
    CtrlRightOn = 0x4000,
    MetaOn = 0x10000,
    MetaLeftOn = 0x20000,
    MetaRightOn = 0x40000,
    CapsLockOn = 0x100000,
    NumLockOn = 0x200000,
    ScrollLockOn = 0x400000,
}
