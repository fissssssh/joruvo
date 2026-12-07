using System.Diagnostics;
using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Keymap;

/// <summary>Live options that are not part of a profile file.</summary>
public sealed class KeymapRuntimeOptions
{
    /// <summary>Master switch. The profile switch key can still toggle this at runtime.</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>Snapshot for the HUD, logs and tests.</summary>
public readonly record struct KeymapRuntimeStatus(
    bool Enabled,
    bool HasProfile,
    string? ProfileName,
    int ActivePointers,
    bool Looking,
    bool FpsMode,
    bool FrameKnown,
    IReadOnlyList<string> HeldKeys)
{
    /// <summary>One-line HUD text, or null when no profile is loaded.</summary>
    public string? Describe()
    {
        if (!HasProfile)
        {
            return null;
        }

        var parts = new List<string>(5) { $"键位 {ProfileName}" };
        if (!Enabled)
        {
            parts.Add("关");
        }

        if (ActivePointers > 0)
        {
            parts.Add("指针 " + ActivePointers);
        }

        if (FpsMode)
        {
            parts.Add("FPS");
        }
        else if (Looking)
        {
            parts.Add("视角");
        }

        if (HeldKeys.Count > 0)
        {
            parts.Add("按 " + string.Join("/", HeldKeys.Take(4)));
        }

        return string.Join(" · ", parts);
    }
}

/// <summary>
/// Runs a compiled keymap: matches key/mouse events against the active profile, schedules button
/// actions (tap/swipe/joystick/fire/lookPad/fps/...) with millisecond timing, allocates touch
/// pointers, leases the camera finger between FPS/fire/mouse-look and leaves unmatched events to
/// the app's native fallback policy.
/// </summary>
public sealed partial class KeymapRuntime : ITouchSink, IDisposable
{
    /// <summary>The UI should call <see cref="Tick"/> at this interval for macro/rapid-tap timing.</summary>
    public const int TickIntervalMs = 4;

    /// <summary>Upper bound for injected look batches; raw input still flushes immediately.</summary>
    public const int LookFlushIntervalMs = MouseLookOptions.TargetFlushIntervalMs;

    /// <summary>
    /// A movement gap at least this long is treated as a new look gesture. Android cancels an
    /// injected touch when the phone screen is touched physically, so the camera finger is lifted
    /// and pressed again at its current position before the new movement is applied. Only the
    /// FPS/mouse-look camera finger is re-pressed: a lookPad finger holds a game button and stays
    /// down until its key is released.
    /// </summary>
    public const int LookRebaseIdleMs = 200;

    private readonly IInputSink _sink;
    private readonly Action<string>? _log;
    private readonly Func<long> _clock;
    private readonly MouseLookController _look;
    private readonly MouseLookController _padLook;
    private readonly Random _random;
    private readonly List<RuntimeAction> _active = [];
    private readonly Dictionary<int, PressedBinding> _pressed = [];
    private readonly Dictionary<PointerButton, PressedBinding> _pressedMouse = [];
    private readonly Dictionary<CompiledAction, JoystickAction> _joysticks = [];
    private readonly HashSet<int> _aliasKeys = [];
    private readonly HashSet<int> _boostKeys = [];
    private readonly HashSet<int> _heldBoostKeys = [];
    private readonly Dictionary<string, int> _lookLeases = new(StringComparer.Ordinal);

    private CompiledProfile? _profile;
    private PointerPool _pool = new();
    private int _frameWidth;
    private int _frameHeight;
    private int _mouseX;
    private int _mouseY;
    private KeymapModifiers _modifiers;
    private string? _orientationWarning;
    private int? _switchKeyDown;
    private long _lastLookFlush;
    private long _lastLookInputMs;
    private bool _disposed;

    private bool _lookPending;
    private PointerButton? _lookButton;
    private int _lookPressX;
    private int _lookPressY;
    private int _lookTravel;
    private bool _mouseLeaseAcquired;
    private bool _lookNotified;
    private bool _fpsMode;
    private KeymapPoint? _pendingCursor;
    private bool _randomOffsetEnabled;
    private int _randomOffsetPixels;

    public KeymapRuntime(
        IInputSink sink,
        KeymapRuntimeOptions? options = null,
        Action<string>? log = null,
        Func<long>? clock = null,
        Random? random = null)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        Options = options ?? new KeymapRuntimeOptions();
        _log = log;
        var stopwatch = Stopwatch.StartNew();
        _clock = clock ?? (() => stopwatch.ElapsedMilliseconds);
        _random = random ?? new Random();
        _look = new MouseLookController(this);
        _padLook = new MouseLookController(this);
    }

    public KeymapRuntimeOptions Options { get; }

    public CompiledProfile? Profile => _profile;

    /// <summary>
    /// True while a look source owns the camera. FPS mode is included because an FPS entered from
    /// a tapToggle waits for the first mouse movement before pressing the camera finger.
    /// </summary>
    public bool IsLooking => _fpsMode || _look.IsActive || _padLook.IsActive;

    /// <summary>True while the persistent FPS look mode is engaged.</summary>
    public bool IsFpsMode => _fpsMode;

    public int ActivePointers => _pool.ActiveCount;

    public bool FrameKnown => _frameWidth > 0 && _frameHeight > 0;

    public KeymapRuntimeStatus Status => new(
        Options.Enabled && _profile is not null,
        _profile is not null,
        _profile?.Name,
        ActivePointers,
        IsLooking,
        _fpsMode,
        FrameKnown,
        [.. _pressed.Values
            .Select(pressed => pressed.Binding?.Label ?? pressed.Binding?.KeyName ?? string.Empty)
            .Where(name => name.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)]);

    /// <summary>One-line HUD text, or null when no profile is loaded.</summary>
    public string? StatusText => Status.Describe();

    /// <summary>Raised when relative mouse look starts or stops (cursor capture in the App).</summary>
    public event Action<bool>? LookStateChanged;

    /// <summary>Raised after leaving FPS mode when the profile asks for a specific cursor position.</summary>
    public event Action<KeymapPoint>? CursorPlacementRequested;

    /// <summary>Raised when the profile or enabled state changes.</summary>
    public event Action? StateChanged;

    /// <summary>Activates a profile or clears the runtime. Always releases pointers from the old profile first.</summary>
    public void SetProfile(CompiledProfile? profile, bool log = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Keep a physically held modifier (for example joystick Boost) across a hot reload; the
        // new profile re-validates which of those keys are still boost keys below.
        ReleaseAll(keepHeldBoosts: true);
        _profile = profile;
        _pressed.Clear();
        _pressedMouse.Clear();
        _joysticks.Clear();
        _aliasKeys.Clear();
        _lookLeases.Clear();
        _boostKeys.Clear();
        if (profile is not null)
        {
            foreach (var binding in profile.Bindings)
            {
                foreach (var boostKey in binding.Action.BoostKeys)
                {
                    _boostKeys.Add(boostKey);
                }
            }
        }

        _heldBoostKeys.IntersectWith(_boostKeys);

        _pool = new PointerPool(ResolveLookPointer(profile));
        _orientationWarning = null;
        ConfigureLook();
        ConfigurePadLook();
        _lookPending = false;
        _lookButton = null;
        _mouseLeaseAcquired = false;
        _fpsMode = false;
        _pendingCursor = null;
        _randomOffsetEnabled = profile?.RandomOffset ?? false;
        _randomOffsetPixels = Math.Clamp(profile?.RandomOffsetPixels ?? 0, 0, 32);
        _lastLookFlush = 0;
        CheckOrientation();

        if (profile is not null && log)
        {
            _log?.Invoke(
                $"keymap: profile \"{profile.Name}\" ({profile.BindingCount} 绑定, " +
                $"{(profile.Mouse.HasAny ? "含鼠标映射" : "无鼠标映射")})");
        }

        StateChanged?.Invoke();
    }

    /// <summary>Sets the video frame size. An active action is released because its coordinates would be stale.</summary>
    public void SetFrameSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The video frame size must be positive.");
        }

        if (width == _frameWidth && height == _frameHeight)
        {
            return;
        }

        if (_active.Count > 0 || _pressed.Count > 0 || _pressedMouse.Count > 0 ||
            _look.IsActive || _padLook.IsActive || _lookPending || _fpsMode)
        {
            // A resolution/rotation change releases stale action coordinates, but the physical
            // boost key may still be down; keep it so the next auto-repeat starts boosted.
            ReleaseAll(keepHeldBoosts: true);
        }

        _frameWidth = width;
        _frameHeight = height;
        _mouseX = (width - 1) / 2;
        _mouseY = (height - 1) / 2;
        _look.SetScreen(new PixelSize(width, height));
        _padLook.SetScreen(new PixelSize(width, height));
        CheckOrientation();
        StateChanged?.Invoke();
    }

    /// <summary>Updates the modifier state used by <c>when</c> conditions and injected key meta state.</summary>
    public void SetModifiers(KeymapModifiers modifiers) => _modifiers = modifiers;

    /// <summary>Returns true when the key was consumed by the keymap; false means "let the native router handle it".</summary>
    public bool KeyDown(int virtualKey, KeymapModifiers modifiers)
    {
        _modifiers = modifiers;
        if (_disposed || _profile is null)
        {
            return false;
        }

        if (_profile.SwitchKey is { } switchKey && MatchesSwitchKey(switchKey, virtualKey))
        {
            _switchKeyDown = virtualKey;
            Options.Enabled = !Options.Enabled;
            // Toggling the whole keymap releases injected input, but a physically held boost key
            // should still apply when the keymap is re-enabled and W repeats.
            ReleaseAll(keepHeldBoosts: true);
            _log?.Invoke("keymap: " + (Options.Enabled ? "enabled" : "disabled") + " (switch key)");
            StateChanged?.Invoke();
            return true;
        }

        if (!Options.Enabled)
        {
            return false;
        }

        var isBoostKey = _boostKeys.Contains(virtualKey);
        if (isBoostKey)
        {
            _heldBoostKeys.Add(virtualKey);
            UpdateJoystickBoosts(_clock());
        }

        if (_pressed.ContainsKey(virtualKey) || _aliasKeys.Contains(virtualKey))
        {
            // Auto-repeat: the binding is already held; do not restart the action.
            return true;
        }

        var binding = FindBinding(virtualKey);
        if (binding is null)
        {
            // A declared boost key belongs to the keymap even when it has no binding of its own;
            // consume it so it does not leak into the device keyboard.
            return isBoostKey;
        }

        StartBinding(binding, virtualKey);
        return true;
    }

    public bool KeyUp(int virtualKey, KeymapModifiers modifiers)
    {
        _modifiers = modifiers;
        if (_disposed)
        {
            return false;
        }

        var isBoostKey = _boostKeys.Contains(virtualKey);
        if (isBoostKey)
        {
            _heldBoostKeys.Remove(virtualKey);
            UpdateJoystickBoosts(_clock());
        }

        if (_switchKeyDown == virtualKey)
        {
            _switchKeyDown = null;
            return true;
        }

        if (_aliasKeys.Remove(virtualKey))
        {
            return true;
        }

        if (!_pressed.Remove(virtualKey, out var pressed))
        {
            return isBoostKey;
        }

        ReleasePressed(pressed, _clock());
        return true;
    }

    public bool MouseDown(PointerButton button, int x, int y)
    {
        SetMousePosition(x, y);
        if (_disposed || _profile is null || !Options.Enabled)
        {
            return false;
        }

        var keymapBinding = FindMouseBinding(button);
        if (keymapBinding is not null)
        {
            if (IsInactiveInFps(keymapBinding.Action))
            {
                // fire/lookPad are only valid inside FPS mode. Outside it, leave the press to the
                // native fallback so menus/backpack buttons remain usable (M6.5).
                return false;
            }

            if (_pressedMouse.ContainsKey(button))
            {
                return true;
            }

            var pressedKeymap = new PressedBinding(keymapBinding, keymapBinding.Action);
            _pressedMouse[button] = pressedKeymap;
            StartAction(keymapBinding.Action, pressedKeymap, _clock());
            return true;
        }

        var binding = _profile.Mouse.ForButton(button);
        if (binding is null)
        {
            return false;
        }

        if (IsInactiveInFps(binding.Action))
        {
            return false;
        }

        if (binding.Look is not null)
        {
            if (_lookButton is not null)
            {
                return true;
            }

            _lookPending = true;
            _lookButton = button;
            _lookPressX = x;
            _lookPressY = y;
            _lookTravel = 0;
            return true;
        }

        if (binding.Action is null || _pressedMouse.ContainsKey(button))
        {
            return binding.Action is not null;
        }

        var pressed = new PressedBinding(null, binding.Action);
        _pressedMouse[button] = pressed;
        StartAction(binding.Action, pressed, _clock());
        return true;
    }

    public bool MouseMove(int x, int y)
    {
        var dx = x - _mouseX;
        var dy = y - _mouseY;
        SetMousePosition(x, y);
        if (_disposed || _profile is null || !Options.Enabled)
        {
            return false;
        }

        if (_padLook.IsActive)
        {
            return true;
        }

        if (_lookPending)
        {
            _lookTravel += Math.Abs(dx) + Math.Abs(dy);
            if (_look.IsActive)
            {
                // FPS/fire already owns the camera finger; this press only added a click candidate.
                _lookPending = false;
                return true;
            }

            if (_lookTravel > 3 && AcquireLook("mouse"))
            {
                _mouseLeaseAcquired = true;
            }

            return true;
        }

        if (_look.IsActive)
        {
            return true;
        }

        return false;
    }

    public bool MouseUp(PointerButton button, int x, int y)
    {
        SetMousePosition(x, y);
        if (_disposed || _profile is null || !Options.Enabled)
        {
            return false;
        }

        if (_pressedMouse.Remove(button, out var pressedMouse))
        {
            ReleasePressed(pressedMouse, _clock());
            return true;
        }

        if (_lookButton == button)
        {
            if (_mouseLeaseAcquired)
            {
                ReleaseLook("mouse");
                _mouseLeaseAcquired = false;
            }

            _lookPending = false;
            _lookButton = null;
            return true;
        }

        return false;
    }

    /// <summary>Mouse wheel; returns false when the profile has no wheel mapping.</summary>
    public bool Wheel(double notches, int x, int y)
    {
        SetMousePosition(x, y);
        if (_disposed || _profile?.Mouse.Wheel is not { } wheel || !Options.Enabled || !FrameKnown)
        {
            return false;
        }

        notches = Math.Clamp(notches, -16, 16);
        if (notches == 0)
        {
            return true;
        }

        var point = wheel.At is { } at ? Resolve(at) : (_mouseX, _mouseY);
        if (point is null)
        {
            return false;
        }

        _sink.Scroll(
            point.Value.X,
            point.Value.Y,
            _frameWidth,
            _frameHeight,
            (float)(wheel.Dx * notches),
            (float)(wheel.Dy * notches));
        return true;
    }

    /// <summary>Relative movement from Raw Input while mouse look is (or is about to be) active.</summary>
    public bool AddLookDelta(int deltaX, int deltaY)
    {
        if (_disposed || !Options.Enabled)
        {
            return false;
        }

        var now = _clock();

        // Touching the phone screen physically cancels the injected touch stream on Android. The
        // server still holds the old pointer down, so a later MOVE alone is ignored until the
        // camera finger lifts and presses again. Do that when continuous mouse input resumes after
        // a pause, which is exactly the pattern after reaching for the phone screen.
        //
        // Only the finger that consumes this movement may be re-pressed. A lookPad finger holds a
        // game button: lifting it ends that hold, and the next press would land where the drag
        // stopped instead of on the anchor. Its contract is to lift on key release only, so it
        // never rebases. While a lookPad consumes the movement the FPS camera finger is idle too;
        // re-pressing it would add a stray touch for no benefit.
        if (!_padLook.IsActive && _look.IsActive &&
            now - _lastLookInputMs >= LookRebaseIdleMs)
        {
            _look.Rebase();
        }

        _lastLookInputMs = now;

        if (_padLook.IsActive)
        {
            _padLook.AddDelta(deltaX, deltaY);
            Flush(now);
            return true;
        }

        if (_look.IsActive)
        {
            _look.AddDelta(deltaX, deltaY);
            Flush(now);
            return true;
        }

        if (_fpsMode)
        {
            // A tapToggle enters FPS right after tapping a game screen (map/backpack). The screen
            // transition can swallow a touch DOWN sent at that moment, which then loses every MOVE
            // until the virtual finger reaches the recenter boundary. Press the camera on the
            // first movement instead: by then the screen is normally ready for camera input.
            if (!AcquireLook("fps"))
            {
                return false;
            }

            _look.AddDelta(deltaX, deltaY);
            Flush(now);
            return true;
        }

        if (!_lookPending)
        {
            return false;
        }

        if (!AcquireLook("mouse"))
        {
            return false;
        }

        _mouseLeaseAcquired = true;
        _look.AddDelta(deltaX, deltaY);
        Flush(now);
        return true;
    }

    /// <summary>Emits buffered look movement and scheduled action steps. Call at ~4 ms from the UI timer.</summary>
    public void Tick()
    {
        if (_disposed)
        {
            return;
        }

        var now = _clock();
        for (var i = _active.Count - 1; i >= 0; i--)
        {
            var action = _active[i];
            action.Tick(now);
            if (action.Finished)
            {
                _active.RemoveAt(i);
            }
        }

        Flush(now);
    }

    /// <summary>Flushes accumulated relative mouse movement (at most every 4 ms).</summary>
    public void Flush() => Flush(_clock());

    private void Flush(long now)
    {
        var pending = (_look.IsActive && _look.HasPendingDelta) ||
                      (_padLook.IsActive && _padLook.HasPendingDelta);
        if (!pending || now - _lastLookFlush < LookFlushIntervalMs)
        {
            return;
        }

        _lastLookFlush = now;
        _look.Flush();
        _padLook.Flush();
    }

    /// <summary>
    /// Samples the look injection counters for the diagnostics log. Raw Input is event-driven;
    /// the flush interval only caps how many MOVEs a high-report-rate mouse can produce.
    /// </summary>
    public MouseLookIoCounters TakeLookCounters() => _look.TakeCounters() + _padLook.TakeCounters();

    /// <summary>Releases every injected pointer/key and stops mouse look. Safe to call repeatedly.</summary>
    public void ReleaseAll() => ReleaseAll(keepHeldBoosts: false);

    /// <summary>
    /// Releases every injected pointer/key. <paramref name="keepHeldBoosts"/> keeps the physical
    /// boost-key set (used by frame/profile changes, where the user is still holding the key).
    /// </summary>
    private void ReleaseAll(bool keepHeldBoosts)
    {
        var now = _clock();
        foreach (var action in _active.ToArray())
        {
            action.Cancel(now);
        }

        _active.Clear();

        foreach (var pressed in _pressed.Values)
        {
            if (pressed.KeyDownSent)
            {
                SendKey(KeyEventAction.Up, pressed.Action.AndroidKeyCode);
            }
        }

        _pressed.Clear();
        _pressedMouse.Clear();
        _joysticks.Clear();
        _aliasKeys.Clear();
        if (!keepHeldBoosts)
        {
            _heldBoostKeys.Clear();
        }

        _lookLeases.Clear();

        if (_look.IsActive)
        {
            _look.Deactivate();
        }

        if (_padLook.IsActive)
        {
            _padLook.Deactivate();
        }

        _lookPending = false;
        _lookButton = null;
        _mouseLeaseAcquired = false;
        _fpsMode = false;
        _pendingCursor = null;
        _pool.ReleaseAll();
        NotifyLookState();

        if (_disposed)
        {
            return;
        }

        StateChanged?.Invoke();
    }

    /// <summary>Drops all state after the session is already gone (still sends best-effort UP messages).</summary>
    public void Reset() => ReleaseAll();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ReleaseAll();
        _disposed = true;
    }

    // ---- matching / dispatch ---------------------------------------------------------------

    private CompiledBinding? FindBinding(int virtualKey)
    {
        if (_profile is null || !_profile.BindingsByKey.TryGetValue(virtualKey, out var candidates))
        {
            return null;
        }

        return Match(candidates);
    }

    private CompiledBinding? FindMouseBinding(PointerButton button)
    {
        if (_profile is null || !_profile.BindingsByMouse.TryGetValue(button, out var candidates))
        {
            return null;
        }

        return Match(candidates);
    }

    /// <summary>fire/lookPad only act in FPS mode; outside it the mouse press is not consumed.</summary>
    private bool IsInactiveInFps(CompiledAction? action) =>
        !_fpsMode && action is { Kind: KeymapActionKind.Fire or KeymapActionKind.LookPad };

    private CompiledBinding? Match(IReadOnlyList<CompiledBinding> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (candidate.When.Matches(_modifiers))
            {
                return candidate;
            }
        }

        return null;
    }

    private void StartBinding(CompiledBinding binding, int virtualKey)
    {
        if (binding.Action.Kind != KeymapActionKind.Joystick)
        {
            foreach (var held in _pressed.Values)
            {
                if (ReferenceEquals(held.Binding, binding))
                {
                    // Another trigger of the same button is already held; consume the repeat.
                    _aliasKeys.Add(virtualKey);
                    return;
                }
            }
        }

        var pressed = new PressedBinding(binding, binding.Action);
        _pressed[virtualKey] = pressed;
        StartAction(binding.Action, pressed, _clock(), virtualKey);
    }

    private void StartAction(CompiledAction action, PressedBinding pressed, long now, int? triggerKey = null)
    {
        switch (action.Kind)
        {
            case KeymapActionKind.Key:
                if (action.KeyMode is KeymapKeyMode.Tap)
                {
                    SendKey(KeyEventAction.Down, action.AndroidKeyCode);
                    SendKey(KeyEventAction.Up, action.AndroidKeyCode);
                }
                else if (action.KeyMode is KeymapKeyMode.Down)
                {
                    SendKey(KeyEventAction.Down, action.AndroidKeyCode);
                    pressed.KeyDownSent = true;
                }
                else
                {
                    SendKey(KeyEventAction.Up, action.AndroidKeyCode);
                }

                break;

            case KeymapActionKind.Text:
                _sink.SetClipboard(ScrcpyProtocol.SequenceInvalid, action.Paste, action.Text ?? string.Empty);
                break;

            case KeymapActionKind.Wheel:
                ExecuteWheel(action);
                break;

            case KeymapActionKind.Macro:
                StartRun(new MacroAction(this, action), now, pressed);
                break;

            case KeymapActionKind.Fps:
                if (action.FpsHold)
                {
                    if (EnterFps())
                    {
                        pressed.FpsHold = true;
                    }
                }
                else
                {
                    ToggleFps(action.CursorAt);
                }

                StateChanged?.Invoke();
                break;

            case KeymapActionKind.Joystick:
            {
                if (triggerKey is null || !action.Directions.TryGetValue(triggerKey.Value, out var direction))
                {
                    _log?.Invoke("keymap: joystick 触发键没有方向映射");
                    break;
                }

                if (!_joysticks.TryGetValue(action, out var stick))
                {
                    stick = new JoystickAction(this, action);
                    if (!stick.Start(now))
                    {
                        _log?.Invoke("keymap: 无法启动 joystick（指针池耗尽或视频尺寸未知）");
                        break;
                    }

                    _active.Add(stick);
                    _joysticks[action] = stick;
                }

                stick.Press(triggerKey.Value, direction, now);
                pressed.Run = stick;
                pressed.JoystickKey = triggerKey;
                StateChanged?.Invoke();
                break;
            }

            case KeymapActionKind.Fire when !_fpsMode:
                _log?.Invoke("keymap: fire 按钮仅在 FPS 模式下生效（先按 FPS 键）");
                break;

            case KeymapActionKind.LookPad when !_fpsMode:
                _log?.Invoke("keymap: lookPad 按钮仅在 FPS 模式下生效（先按 FPS 键）");
                break;

            case KeymapActionKind.Tap:
            case KeymapActionKind.LongPress:
            case KeymapActionKind.Swipe:
            case KeymapActionKind.TapToggle:
            case KeymapActionKind.DoubleTap:
            case KeymapActionKind.Fire:
            case KeymapActionKind.LookPad:
            {
                var run = CreateRun(action);
                if (run is not null)
                {
                    StartRun(run, now, pressed);
                }

                break;
            }
        }
    }

    private bool StartRun(RuntimeAction run, long now, PressedBinding pressed)
    {
        if (!run.Start(now))
        {
            _log?.Invoke("keymap: 无法启动 " + run.Describe + "（指针池耗尽或视频尺寸未知）");
            return false;
        }

        pressed.Run = run;
        _active.Add(run);
        StateChanged?.Invoke();
        return true;
    }

    private RuntimeAction? CreateRun(CompiledAction action)
    {
        return action.Kind switch
        {
            KeymapActionKind.Tap or KeymapActionKind.LongPress => new TapAction(this, action),
            KeymapActionKind.Swipe => new SwipeAction(this, action),
            KeymapActionKind.TapToggle => new TapToggleAction(this, action),
            KeymapActionKind.DoubleTap => new DoubleTapAction(this, action),
            KeymapActionKind.Fire => new FireAction(this, action),
            KeymapActionKind.LookPad => new LookPadAction(this, action),
            _ => null,
        };
    }

    /// <summary>Releases every held binding of one action kind (used when FPS mode ends).</summary>
    private void ReleaseHeldKind(KeymapActionKind kind)
    {
        var now = _clock();
        foreach (var pair in _pressed.ToList())
        {
            if (pair.Value.Action.Kind != kind)
            {
                continue;
            }

            _pressed.Remove(pair.Key);
            ReleasePressed(pair.Value, now);
        }

        foreach (var pair in _pressedMouse.ToList())
        {
            if (pair.Value.Action.Kind != kind)
            {
                continue;
            }

            _pressedMouse.Remove(pair.Key);
            ReleasePressed(pair.Value, now);
        }
    }

    private void ReleasePressed(PressedBinding pressed, long now)
    {
        if (pressed.Run is JoystickAction stick && pressed.JoystickKey is { } joystickKey)
        {
            stick.ReleaseKey(joystickKey, now);
            if (stick.Finished)
            {
                _active.Remove(stick);
                _joysticks.Remove(stick.Spec);
            }

            StateChanged?.Invoke();
            return;
        }

        if (pressed.FpsHold)
        {
            ExitFps(pressed.Action.CursorAt);
            StateChanged?.Invoke();
            return;
        }

        if (pressed.Run is { } run)
        {
            run.Release(now);
            if (run.Finished)
            {
                _active.Remove(run);
            }
        }

        if (pressed.KeyDownSent)
        {
            SendKey(KeyEventAction.Up, pressed.Action.AndroidKeyCode);
        }

        StateChanged?.Invoke();
    }

    private void UpdateJoystickBoosts(long now)
    {
        foreach (var stick in _joysticks.Values)
        {
            stick.UpdateBoost(_heldBoostKeys, now);
        }
    }

    private void ExecuteWheel(CompiledAction action)
    {
        if (!FrameKnown)
        {
            return;
        }

        var point = action.At is { } at ? Resolve(at) : (_mouseX, _mouseY);
        if (point is null)
        {
            return;
        }

        _sink.Scroll(
            point.Value.X,
            point.Value.Y,
            _frameWidth,
            _frameHeight,
            (float)action.WheelDx,
            (float)action.WheelDy);
    }

    // ---- mouse look and coordinates ---------------------------------------------------------

    private void ConfigureLook()
    {
        var look = _profile?.Look;
        _look.Options.Sensitivity = look?.Sensitivity ?? 1.0;
        _look.Options.InvertY = look?.InvertY ?? false;
        _look.Options.PointerId = look?.Pointer ?? 0;
        _look.Options.CenterX = look?.Center.X ?? 0.50;
        _look.Options.CenterY = look?.Center.Y ?? 0.50;
        _look.Options.RadiusX = Math.Clamp(look?.Radius.X ?? 0.20, 0.01, 0.45);
        _look.Options.RadiusY = Math.Clamp(look?.Radius.Y ?? 0.26, 0.01, 0.45);
        _look.Options.Mode = look?.Mode ?? MouseLookMode.Recenter;
        _look.SetScreen(new PixelSize(_frameWidth, _frameHeight));
    }

    /// <summary>
    /// FPS/fire use the global camera finger even when a profile has no mouseLook entry; reserve
    /// pointer 0 in that case so a normal button can never reuse the same Android pointer id.
    /// </summary>
    private static int ResolveLookPointer(CompiledProfile? profile)
    {
        if (profile is null)
        {
            return -1;
        }

        if (profile.LookPointer >= 0)
        {
            return profile.LookPointer;
        }

        if (profile.Look is { } look)
        {
            return look.Pointer;
        }

        foreach (var binding in profile.Bindings)
        {
            if (binding.Action.Kind is KeymapActionKind.Fps or KeymapActionKind.Fire or
                KeymapActionKind.TapToggle)
            {
                return 0;
            }
        }

        return -1;
    }

    private void ConfigurePadLook()
    {
        _padLook.Options.Sensitivity = 1.0;
        _padLook.Options.InvertY = false;
        _padLook.Options.PointerId = 0;
        _padLook.Options.CenterX = 0.5;
        _padLook.Options.CenterY = 0.5;
        _padLook.Options.RadiusX = 0.08;
        _padLook.Options.RadiusY = 0.08;
        // lookPad is a "hold to glance" control: lifting the finger when the virtual stick hits the
        // radius makes some games cancel the hold (PUBG small eye). Clamp instead, so the finger
        // stays down until the trigger key is released. It also never needs the tap-guard MOVE:
        // a release-time synthetic drag could leave the configured radius (up to the screen edge).
        _padLook.Options.Mode = MouseLookMode.Clamp;
        _padLook.Options.GuardTap = false;
        _padLook.SetScreen(new PixelSize(_frameWidth, _frameHeight));
    }

    /// <summary>
    /// Adds one look lease. Several buttons can rotate the camera (FPS mode, fire, mouse look);
    /// the first lease presses the look finger and the last release lifts it.
    /// </summary>
    private bool AcquireLook(string source)
    {
        _lookLeases.TryGetValue(source, out var count);
        _lookLeases[source] = count + 1;

        if (_look.IsActive)
        {
            _lookPending = false;
            _lastLookInputMs = _clock();
            return true;
        }

        try
        {
            _look.Activate();
        }
        catch (InvalidOperationException)
        {
            _log?.Invoke("keymap: 鼠标视角需要先收到视频帧");
            if (count == 0)
            {
                _lookLeases.Remove(source);
            }
            else
            {
                _lookLeases[source] = count;
            }

            return false;
        }

        _lookPending = false;
        _lookTravel = 0;
        _lastLookFlush = 0;
        _lastLookInputMs = _clock();
        NotifyLookState();
        StateChanged?.Invoke();
        return true;
    }

    private void ReleaseLook(string source)
    {
        if (!_lookLeases.TryGetValue(source, out var count))
        {
            return;
        }

        if (count <= 1)
        {
            _lookLeases.Remove(source);
        }
        else
        {
            _lookLeases[source] = count - 1;
        }

        if (_lookLeases.Count == 0 && _look.IsActive)
        {
            _look.Deactivate();
        }

        NotifyLookState();
        TryFlushCursor();
        StateChanged?.Invoke();
    }

    private void ToggleFps(KeymapPoint? cursorAt, bool deferLookPress = false)
    {
        if (_fpsMode)
        {
            ExitFps(cursorAt);
        }
        else
        {
            EnterFps(deferLookPress);
        }
    }

    private bool EnterFps(bool deferLookPress = false)
    {
        if (_fpsMode)
        {
            // Someone else already owns FPS mode; a hold button must not take over its release.
            return false;
        }

        _fpsMode = true;
        _pendingCursor = null;
        if (deferLookPress && FrameKnown && !_look.IsActive)
        {
            // tapToggle just tapped a game screen. Pressing the camera finger now can be swallowed
            // by the screen transition; AddLookDelta presses it on the first real mouse movement.
            NotifyLookState();
            StateChanged?.Invoke();
            return true;
        }

        if (!AcquireLook("fps"))
        {
            _fpsMode = false;
            return false;
        }

        StateChanged?.Invoke();
        return true;
    }

    private void ExitFps(KeymapPoint? cursorAt)
    {
        if (!_fpsMode)
        {
            return;
        }

        _fpsMode = false;
        ReleaseHeldKind(KeymapActionKind.Fire);
        // lookPad is FPS-only like fire; leaving FPS must not leave its second finger down.
        ReleaseHeldKind(KeymapActionKind.LookPad);
        if (cursorAt is not null)
        {
            _pendingCursor = cursorAt;
        }

        ReleaseLook("fps");
        // A deferred tapToggle FPS has no look lease yet, so ReleaseLook returns without notifying;
        // the host must still learn that cursor capture can stop.
        NotifyLookState();
        TryFlushCursor();
        StateChanged?.Invoke();
    }

    private void NotifyLookState()
    {
        var active = IsLooking;
        if (active == _lookNotified)
        {
            return;
        }

        _lookNotified = active;
        LookStateChanged?.Invoke(active);
    }

    private void TryFlushCursor()
    {
        if (_pendingCursor is not { } point || IsLooking)
        {
            return;
        }

        _pendingCursor = null;
        CursorPlacementRequested?.Invoke(point);
    }

    private void SetMousePosition(int x, int y)
    {
        _mouseX = FrameKnown ? Math.Clamp(x, 0, _frameWidth - 1) : x;
        _mouseY = FrameKnown ? Math.Clamp(y, 0, _frameHeight - 1) : y;
    }

    private (int X, int Y)? Resolve(KeymapPoint point, bool jitter = false)
    {
        if (!FrameKnown)
        {
            return null;
        }

        var x = (int)Math.Round(point.X * (_frameWidth - 1));
        var y = (int)Math.Round(point.Y * (_frameHeight - 1));
        if (jitter && HumanizeEnabled)
        {
            var angle = _random.NextDouble() * Math.PI * 2;
            var radius = Math.Sqrt(_random.NextDouble()) * _randomOffsetPixels;
            x += (int)Math.Round(Math.Cos(angle) * radius);
            y += (int)Math.Round(Math.Sin(angle) * radius);
        }

        return ClampToFrame(x, y);
    }

    /// <summary>
    /// Profile-level human-like jitter. It is controlled by the existing <c>randomOffset</c> /
    /// <c>randomOffsetPixels</c> fields so old profiles keep working without a schema change.
    /// </summary>
    private bool HumanizeEnabled => _randomOffsetEnabled && _randomOffsetPixels > 0;

    /// <summary>Random point inside a circle around (x,y); used for finger lift and small tremors.</summary>
    private (int X, int Y) JitterAround(int x, int y, int radiusPixels)
    {
        if (!HumanizeEnabled || radiusPixels <= 0)
        {
            return ClampToFrame(x, y);
        }

        var angle = _random.NextDouble() * Math.PI * 2;
        var radius = Math.Sqrt(_random.NextDouble()) * radiusPixels;
        return ClampToFrame(
            x + (int)Math.Round(Math.Cos(angle) * radius),
            y + (int)Math.Round(Math.Sin(angle) * radius));
    }

    /// <summary>
    /// A small random shift at finger-up. Human taps rarely lift at exactly the landing pixel;
    /// the radius stays below the landing offset so a tap does not look like a drag.
    /// </summary>
    private (int X, int Y) JitterLiftPoint(int x, int y) =>
        JitterAround(x, y, Math.Max(1, _randomOffsetPixels / 2));

    /// <summary>Human tap duration variation (up to ±20%, scaled by <c>randomOffsetPixels</c>).</summary>
    private int JitterDuration(int durationMs)
    {
        if (!HumanizeEnabled || durationMs <= 0)
        {
            return durationMs;
        }

        var ratio = Math.Min(0.20, 0.04 + _randomOffsetPixels * 0.01);
        var delta = Math.Max(2, (int)Math.Round(durationMs * ratio));
        return Math.Max(1, durationMs + _random.Next(-delta, delta + 1));
    }

    /// <summary>Human joystick transition time variation (smoothing ±20%).</summary>
    private int JitterSmoothing(int smoothingMs)
    {
        if (!HumanizeEnabled || smoothingMs <= 0)
        {
            return smoothingMs;
        }

        var delta = Math.Max(2, (int)Math.Round(smoothingMs * 0.20));
        return Math.Max(1, smoothingMs + _random.Next(-delta, delta + 1));
    }

    /// <summary>
    /// Human thumb direction: pressure is never exactly at 0/45/90 degrees, so the joystick vector
    /// is rotated by a small random angle and its length is scaled slightly (both derived from
    /// <c>randomOffsetPixels</c>).
    /// </summary>
    private (double X, double Y) JitterDirection(double x, double y)
    {
        if (!HumanizeEnabled)
        {
            return (x, y);
        }

        var maxDegrees = Math.Min(8.0, _randomOffsetPixels * 0.75);
        var angle = (_random.NextDouble() * 2 - 1) * maxDegrees * Math.PI / 180;
        var cos = Math.Cos(angle);
        var sin = Math.Sin(angle);
        var rotatedX = x * cos - y * sin;
        var rotatedY = x * sin + y * cos;

        var maxScale = Math.Min(0.08, _randomOffsetPixels * 0.005);
        var scale = 1 + (_random.NextDouble() * 2 - 1) * maxScale;
        return (rotatedX * scale, rotatedY * scale);
    }

    /// <summary>
    /// Adds a small perpendicular bow to a straight path: a thumb arcs instead of moving on a
    /// perfect line. Returns the quadratic Bézier control point.
    /// </summary>
    private (int X, int Y) AddPathBend(int startX, int startY, int endX, int endY, double maxFraction)
    {
        var controlX = (startX + endX) / 2.0;
        var controlY = (startY + endY) / 2.0;
        if (!HumanizeEnabled)
        {
            return ((int)Math.Round(controlX), (int)Math.Round(controlY));
        }

        var dx = endX - startX;
        var dy = endY - startY;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 2)
        {
            return ((int)Math.Round(controlX), (int)Math.Round(controlY));
        }

        var maxBend = Math.Min(_randomOffsetPixels, length * maxFraction);
        var bend = (_random.NextDouble() * 2 - 1) * maxBend;
        controlX += -dy / length * bend;
        controlY += dx / length * bend;
        return ((int)Math.Round(controlX), (int)Math.Round(controlY));
    }

    /// <summary>
    /// Control points for a thumb-like joystick transition: a gentle S curve with a larger bow near
    /// the start and a smaller correction near the target. Straight thirds are used when
    /// humanization is disabled.
    /// </summary>
    private (int C1X, int C1Y, int C2X, int C2Y) BuildJoystickPath(
        int startX,
        int startY,
        int endX,
        int endY)
    {
        var dx = endX - startX;
        var dy = endY - startY;
        var c1X = startX + dx / 3.0;
        var c1Y = startY + dy / 3.0;
        var c2X = startX + dx * 2.0 / 3.0;
        var c2Y = startY + dy * 2.0 / 3.0;
        if (!HumanizeEnabled)
        {
            return ((int)Math.Round(c1X), (int)Math.Round(c1Y), (int)Math.Round(c2X), (int)Math.Round(c2Y));
        }

        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 4)
        {
            return ((int)Math.Round(c1X), (int)Math.Round(c1Y), (int)Math.Round(c2X), (int)Math.Round(c2Y));
        }

        // A thumb arcs across the stick rather than along one perfectly straight line. Scale the
        // bow with the configured random amplitude, but never let it dominate the direction.
        var maxBend = Math.Min(Math.Max(3, _randomOffsetPixels * 4.0), length * 0.20);
        var sign = _random.Next(2) == 0 ? -1 : 1;
        var bend1 = sign * maxBend * (0.55 + _random.NextDouble() * 0.45);
        var bend2 = -sign * maxBend * (0.15 + _random.NextDouble() * 0.25);
        var t1 = 0.25 + _random.NextDouble() * 0.12;
        var t2 = 0.65 + _random.NextDouble() * 0.12;
        var perpX = -dy / length;
        var perpY = dx / length;

        c1X = startX + dx * t1 + perpX * bend1;
        c1Y = startY + dy * t1 + perpY * bend1;
        c2X = startX + dx * t2 + perpX * bend2;
        c2Y = startY + dy * t2 + perpY * bend2;
        return ((int)Math.Round(c1X), (int)Math.Round(c1Y), (int)Math.Round(c2X), (int)Math.Round(c2Y));
    }

    private (int X, int Y) ClampToFrame(int x, int y) => FrameKnown
        ? (Math.Clamp(x, 0, _frameWidth - 1), Math.Clamp(y, 0, _frameHeight - 1))
        : (x, y);

    private void SendTouch(MotionAction action, int pointerId, int x, int y, bool droppable)
    {
        if (!FrameKnown)
        {
            return;
        }

        _sink.Touch(
            action,
            pointerId,
            x,
            y,
            _frameWidth,
            _frameHeight,
            MotionButton.None,
            MotionButton.None,
            droppable);
    }

    private void SendKey(KeyEventAction action, int androidKeyCode)
    {
        _sink.Key(action, androidKeyCode, 0, CurrentMetaState());
    }

    private MetaState CurrentMetaState()
    {
        return AndroidKeyMap.MetaFromModifiers(
            shift: (_modifiers & KeymapModifiers.Shift) != 0,
            control: (_modifiers & KeymapModifiers.Control) != 0,
            alt: (_modifiers & KeymapModifiers.Alt) != 0,
            windows: (_modifiers & KeymapModifiers.Windows) != 0);
    }

    private static bool MatchesSwitchKey(int switchKey, int virtualKey)
    {
        foreach (var key in KeymapNames.MatchingKeys(switchKey))
        {
            if (key == virtualKey)
            {
                return true;
            }
        }

        return false;
    }

    // ---- ITouchSink (mouse look) ------------------------------------------------------------

    void ITouchSink.TouchDown(int pointerId, int x, int y, int screenWidth, int screenHeight)
    {
        _sink.Touch(
            MotionAction.Down, pointerId, x, y, screenWidth, screenHeight,
            MotionButton.None, MotionButton.None, droppable: false);
    }

    void ITouchSink.TouchMove(int pointerId, int x, int y, int screenWidth, int screenHeight)
    {
        _sink.Touch(
            MotionAction.Move, pointerId, x, y, screenWidth, screenHeight,
            MotionButton.None, MotionButton.None, droppable: true);
    }

    void ITouchSink.TouchUp(int pointerId, int x, int y, int screenWidth, int screenHeight)
    {
        _sink.Touch(
            MotionAction.Up, pointerId, x, y, screenWidth, screenHeight,
            MotionButton.None, MotionButton.None, droppable: false);
    }

    private void CheckOrientation()
    {
        if (_profile?.Orientation is not { } orientation || !FrameKnown)
        {
            return;
        }

        var landscape = _frameWidth >= _frameHeight;
        var matches = orientation == "landscape" ? landscape : !landscape;
        if (matches)
        {
            _orientationWarning = null;
            return;
        }

        var warning = $"{_profile.Name}:{orientation}:{_frameWidth}x{_frameHeight}";
        if (string.Equals(_orientationWarning, warning, StringComparison.Ordinal))
        {
            return;
        }

        _orientationWarning = warning;
        _log?.Invoke(
            $"keymap: profile \"{_profile.Name}\" 期望 {orientation}，当前画面为 " +
            (landscape ? "landscape" : "portrait") + "，请检查坐标。");
    }

    private sealed class PressedBinding(CompiledBinding? binding, CompiledAction action)
    {
        public CompiledBinding? Binding { get; } = binding;

        public CompiledAction Action { get; } = action;

        public RuntimeAction? Run { get; set; }

        public bool KeyDownSent { get; set; }

        /// <summary>Actual trigger key for a shared joystick action.</summary>
        public int? JoystickKey { get; set; }

        /// <summary>FPS look is leased while the trigger is held.</summary>
        public bool FpsHold { get; set; }
    }
}
