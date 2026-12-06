namespace Joruvo.Core.Protocol;

/// <summary>android.view.MotionEvent actions used by scrcpy.</summary>
public enum MotionAction : byte
{
    Down = 0,
    Up = 1,
    Move = 2,
    Cancel = 3,
    Outside = 4,
    PointerDown = 5,
    PointerUp = 6,
    HoverMove = 7,
    Scroll = 8,
    HoverEnter = 9,
    HoverExit = 10,
    ButtonPress = 11,
    ButtonRelease = 12,
}

/// <summary>android.view.MotionEvent button bits.</summary>
[Flags]
public enum MotionButton : uint
{
    None = 0,
    Primary = 1,
    Secondary = 2,
    Tertiary = 4,
    Back = 8,
    Forward = 16,
}
