using Joruvo.Input;

namespace Joruvo.Keymap;

/// <summary>Action types supported by schema version 1.</summary>
public enum KeymapActionKind
{
    Tap,

    /// <summary>A tap with a long default duration; it releases by itself.</summary>
    LongPress,

    /// <summary>A swipe from <see cref="CompiledAction.From"/> to <see cref="CompiledAction.To"/>.</summary>
    Swipe,

    /// <summary>Android key injection (kept for macro steps and mouse mappings).</summary>
    Key,

    /// <summary>Clipboard/text injection (kept for macro steps and mouse mappings).</summary>
    Text,

    Wheel,
    Macro,

    /// <summary>Enter/leave persistent FPS look mode (toggle or hold).</summary>
    Fps,

    /// <summary>Tap, then toggle FPS mode; on exit place the host cursor at <see cref="CompiledAction.CursorAt"/>.</summary>
    TapToggle,

    /// <summary>One tap on key down and a second tap on key up.</summary>
    DoubleTap,

    /// <summary>Hold a touch while the key is down and rotate the view with the mouse at the same time.</summary>
    Fire,

    /// <summary>Relative drag camera pad anchored at the button position (hold-to-look pad).</summary>
    LookPad,

    /// <summary>Digital four-direction joystick driven by several keys.</summary>
    Joystick,
}

/// <summary>Direction of one joystick trigger key.</summary>
public enum JoystickDirection
{
    Up,
    Down,
    Left,
    Right,
}

public enum KeymapEasing
{
    Linear,
    EaseOut,
}

public enum KeymapKeyMode
{
    Tap,
    Down,
    Up,
}

/// <summary>A normalized point (0–1 of the video frame). Resolution to pixels happens at runtime.</summary>
public readonly record struct KeymapPoint(double X, double Y)
{
    public KeymapPoint Clamp() => new(Math.Clamp(X, 0, 1), Math.Clamp(Y, 0, 1));
}

/// <summary>Modifier condition for a binding (<c>when: "shift+ctrl"</c>).</summary>
public readonly record struct CompiledWhen(KeymapModifiers Modifiers)
{
    public static CompiledWhen None => default;

    public bool Matches(KeymapModifiers modifiers) => (modifiers & Modifiers) == Modifiers;
}

/// <summary>One compiled macro step; a null <see cref="Action"/> is a pure wait.</summary>
public sealed record CompiledMacroStep(int DelayMs, CompiledAction? Action);

/// <summary>A validated, normalized action. All coordinates are normalized to the video frame.</summary>
public sealed class CompiledAction
{
    public required KeymapActionKind Kind { get; init; }

    public KeymapPoint? At { get; init; }

    public KeymapPoint? From { get; init; }

    public KeymapPoint? To { get; init; }

    public KeymapPoint? Center { get; init; }

    public double RadiusX { get; init; }

    public double RadiusY { get; init; }

    /// <summary>
    /// Single normalized circle radius (fraction of the shorter video side). Used by joysticks so
    /// they stay circular on every aspect ratio; lookPad/fps keep <see cref="RadiusX"/>/<see cref="RadiusY"/>.
    /// </summary>
    public double Radius { get; init; }

    public int DurationMs { get; init; }

    /// <summary>Delay between DOWN and the first MOVE (swipe hold duration).</summary>
    public int DelayMs { get; init; }

    public int IntervalMs { get; init; }

    public int Steps { get; init; }

    public bool Hold { get; init; }

    public bool Repeat { get; init; }

    public KeymapEasing Easing { get; init; }

    public int? Pointer { get; init; }

    public int AndroidKeyCode { get; init; }

    public KeymapKeyMode KeyMode { get; init; }

    public string? Text { get; init; }

    public bool Paste { get; init; }

    public double WheelDx { get; init; }

    public double WheelDy { get; init; }

    /// <summary>Host cursor target after leaving FPS mode (normalized).</summary>
    public KeymapPoint? CursorAt { get; init; }

    /// <summary>FPS mode holds the look only while the key is down.</summary>
    public bool FpsHold { get; init; }

    /// <summary>Optional lookPad sensitivity (0 = default 1.0).</summary>
    public double LookSensitivity { get; init; }

    /// <summary>Optional lookPad vertical-axis inversion; null means not inverted.</summary>
    public bool? LookInvertY { get; init; }

    /// <summary>Joystick trigger key to direction map.</summary>
    public IReadOnlyDictionary<int, JoystickDirection> Directions { get; init; } =
        new Dictionary<int, JoystickDirection>();

    /// <summary>Joystick movement distance as a multiple of <see cref="Radius"/> (1 = one radius).</summary>
    public double Strength { get; init; } = 1;

    /// <summary>Keyboard keys that double the Up movement distance while held (generic modifiers expand).</summary>
    public IReadOnlyList<int> BoostKeys { get; init; } = [];

    /// <summary>
    /// Joystick target smoothing time in milliseconds. 0 means immediate for a deterministic profile
    /// and an automatically derived (thumb-speed limited) settle time when humanization is on.
    /// </summary>
    public int SmoothingMs { get; init; }

    /// <summary>Joystick presses reach a slightly shorter distance (breaks the fixed radius).</summary>
    public bool StrengthJitter { get; init; } = true;

    public IReadOnlyList<CompiledMacroStep> MacroSteps { get; init; } = [];
}

/// <summary>A button after trigger resolution, coordinate normalization and condition parsing.</summary>
public sealed record CompiledBinding(
    int VirtualKey,
    string KeyName,
    CompiledAction Action,
    CompiledWhen When)
{
    /// <summary>Every keyboard trigger of this button (a joystick has four).</summary>
    public IReadOnlyList<int> VirtualKeys { get; init; } = [VirtualKey];

    /// <summary>Optional mouse trigger; the button is then also dispatched from MouseDown/MouseUp.</summary>
    public PointerButton? MouseButton { get; init; }

    /// <summary>Optional stable id from the JSON (useful for overlays/editor logs).</summary>
    public string? Id { get; init; }

    /// <summary>Optional human-readable label.</summary>
    public string? Label { get; init; }

    /// <summary>Optional free-form comment.</summary>
    public string? Comment { get; init; }

    /// <summary>Optional visual overlay button size in normalized canvas coordinates.</summary>
    public KeymapPoint? Box { get; init; }

    /// <summary>True when the live projection overlay must not draw this button.</summary>
    public bool Hidden { get; init; }
}

/// <summary>Mouse-look tuning from a profile; null properties fall back to the global settings.</summary>
public sealed record CompiledMouseLook(
    double? Sensitivity,
    bool? InvertY,
    int Pointer,
    KeymapPoint Center,
    KeymapPoint Radius,
    MouseLookMode Mode);

/// <summary>A mouse button remap: either an action (tap/key/…) or relative mouse look.</summary>
public sealed record CompiledMouseBinding(CompiledAction? Action, CompiledMouseLook? Look);

/// <summary>Wheel behaviour; <see cref="Dx"/>/<see cref="Dy"/> are multiplied by the notch count.</summary>
public sealed record CompiledWheel(double Dx, double Dy, KeymapPoint? At);

/// <summary>All mouse remaps of a profile.</summary>
public sealed class CompiledMouseConfig
{
    public CompiledMouseBinding? Left { get; init; }

    public CompiledMouseBinding? Right { get; init; }

    public CompiledMouseBinding? Middle { get; init; }

    public CompiledMouseBinding? X1 { get; init; }

    public CompiledMouseBinding? X2 { get; init; }

    public CompiledWheel? Wheel { get; init; }

    /// <summary>The reserved pointer used by relative mouse look, or -1 when the profile has no look.</summary>
    public int LookPointer { get; init; } = -1;

    public bool HasAny =>
        Left is not null || Right is not null || Middle is not null || X1 is not null || X2 is not null || Wheel is not null;

    public CompiledMouseBinding? ForButton(PointerButton button)
    {
        return button switch
        {
            PointerButton.Left => Left,
            PointerButton.Right => Right,
            PointerButton.Middle => Middle,
            PointerButton.X1 => X1,
            PointerButton.X2 => X2,
            _ => null,
        };
    }
}

/// <summary>An immutable, fully validated profile used by <see cref="KeymapRuntime"/>.</summary>
public sealed class CompiledProfile
{
    public required string Name { get; init; }

    public string? Description { get; init; }

    public required string SourcePath { get; init; }

    public int Priority { get; init; }

    public string? Package { get; init; }

    public string? Activity { get; init; }

    public string? Orientation { get; init; }

    public int? SwitchKey { get; init; }

    public required IReadOnlyList<CompiledBinding> Bindings { get; init; }

    /// <summary>Bindings indexed by every virtual key that can trigger them (generic modifiers expand).</summary>
    public required IReadOnlyDictionary<int, IReadOnlyList<CompiledBinding>> BindingsByKey { get; init; }

    /// <summary>Buttons that use a mouse trigger, keyed by the mouse button.</summary>
    public IReadOnlyDictionary<PointerButton, IReadOnlyList<CompiledBinding>> BindingsByMouse { get; init; } =
        new Dictionary<PointerButton, IReadOnlyList<CompiledBinding>>();

    public required CompiledMouseConfig Mouse { get; init; }

    /// <summary>
    /// Camera/look settings: the FPS button's flat at/radius/lookMode, or a
    /// <c>mouse.mouseLook</c> block.
    /// </summary>
    public CompiledMouseLook? Look { get; init; }

    /// <summary>
    /// The button that carries <see cref="Look"/> (null for <c>mouse.mouseLook</c>).
    /// Its <see cref="CompiledAction.At"/> is the camera centre and the on-screen key cap.
    /// </summary>
    public CompiledBinding? LookOwner { get; init; }

    /// <summary>The pointer id reserved for the camera finger, or -1.</summary>
    public int LookPointer { get; init; } = -1;

    /// <summary>Human-like jitter for touch points, click timing and motion paths.</summary>
    public bool RandomOffset { get; init; } = true;

    /// <summary>Base jitter radius/scale in pixels (0 disables it).</summary>
    public int RandomOffsetPixels { get; init; } = 4;

    public int BindingCount => Bindings.Count;

    public bool HasBindingsFor(int virtualKey) => BindingsByKey.ContainsKey(virtualKey);
}
