using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Keymap.Tests;

/// <summary>M5 button model: multiple triggers, mouse triggers and finger-like button presets.</summary>
public sealed class KeymapButtonTests
{
    private static (KeymapRuntime Runtime, RecordingInputSink Sink, TestClock Clock) Create(
        string bindings,
        int width = 1000,
        int height = 500)
    {
        var profile = KeymapTestKit.CompileBindings(bindings);
        var sink = new RecordingInputSink();
        var clock = new TestClock();
        var runtime = new KeymapRuntime(sink, clock: clock.Read);
        runtime.SetProfile(profile);
        runtime.SetFrameSize(width, height);
        return (runtime, sink, clock);
    }

    /// <summary>Press and release the F9 FPS toggle used by the button tests.</summary>
    private static void ToggleFps(KeymapRuntime runtime)
    {
        var key = KeymapTestKit.Vk("F9");
        runtime.KeyDown(key, KeymapModifiers.None);
        runtime.KeyUp(key, KeymapModifiers.None);
    }

    [Fact]
    public void KeyCode_AcceptsKeyboardAndMouseInOneField()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [
          { "key": "KeyW", "name": "前进", "comment": "PC WASD", "type": "tap", "at": [0.3, 0.3] },
          { "key": "MouseLeft", "name": "开火", "type": "tap", "at": [0.8, 0.8] }
        ]
        """);

        Assert.True(profile.HasBindingsFor(KeymapTestKit.Vk("W")));
        Assert.Single(profile.BindingsByMouse[PointerButton.Left]);
        var keyboard = profile.Bindings.Single(binding => binding.KeyName == "W");
        Assert.Equal("前进", keyboard.Label);
        Assert.Equal("PC WASD", keyboard.Comment);
    }

    [Fact]
    public void HiddenButton_StillTriggersAndDefaultsToVisible()
    {
        var (runtime, sink, _) = Create("""
        [
          { "key": "Space", "type": "tap", "at": [0.5, 0.5], "hidden": true },
          { "key": "F9", "type": "fps", "at": [0.5, 0.5] }
        ]
        """);

        Assert.True(runtime.Profile!.Bindings[0].Hidden);
        Assert.False(runtime.Profile.Bindings[1].Hidden);

        // Hidden only affects presentation; the trigger still injects its touch.
        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("Space"), KeymapModifiers.None));
        Assert.Single(sink.Touches("Down"));
        Assert.True(runtime.KeyUp(KeymapTestKit.Vk("Space"), KeymapModifiers.None));
    }

    [Fact]
    public void KeycodeProperty_CanTriggerAButton()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "keycode": "MouseLeft", "type": "tap", "at": [0.5, 0.5] }]
        """);

        Assert.Single(profile.BindingsByMouse[PointerButton.Left]);
        Assert.Empty(profile.Bindings[0].VirtualKeys);
    }

    [Fact]
    public void Fps_FlatLookUsesAtAsTheCameraCentre()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "look",
          "randomOffset": false,
          "bindings": [
            {
              "key": "F9", "type": "fps", "mode": "toggle",
              "at": [0.4, 0.45], "radius": [0.2, 0.26],
              "lookMode": "recenter", "sensitivity": 1.0
            },
            { "key": "Space", "type": "tap", "at": [0.5, 0.5] }
          ]
        }
        """);
        var sink = new RecordingInputSink();
        var clock = new TestClock();
        var runtime = new KeymapRuntime(sink, clock: clock.Read);
        runtime.SetProfile(profile);
        runtime.SetFrameSize(1000, 500);

        Assert.Equal(0, profile.LookPointer);
        Assert.NotNull(profile.Look);
        Assert.Equal(0.4, profile.Look!.Center.X, 4);
        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("F9"), KeymapModifiers.None));
        Assert.True(runtime.IsLooking);
        // The camera finger is pressed on the FPS button itself (at), not at the screen centre.
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 0 400,225", StringComparison.Ordinal));

        runtime.KeyDown(KeymapTestKit.Vk("Space"), KeymapModifiers.None);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 1 500,250", StringComparison.Ordinal));
        runtime.KeyUp(KeymapTestKit.Vk("Space"), KeymapModifiers.None);
        runtime.KeyUp(KeymapTestKit.Vk("F9"), KeymapModifiers.None);
    }

    [Fact]
    public void RandomOffset_IsAppliedAndCanBeDisabled()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "jitter",
          "randomOffset": true,
          "randomOffsetPixels": 6,
          "bindings": [
            { "key": "Space", "type": "tap", "at": [0.5, 0.5], "hold": true }
          ]
        }
        """);
        var sink = new RecordingInputSink();
        var runtime = new KeymapRuntime(sink, random: new Random(1234));
        runtime.SetProfile(profile);
        runtime.SetFrameSize(100, 100);

        runtime.KeyDown(KeymapTestKit.Vk("Space"), KeymapModifiers.None);
        var down = Assert.Single(sink.Touches("Down"));
        var coordinates = down.Split(' ')[3].Split(',');
        var x = int.Parse(coordinates[0], System.Globalization.CultureInfo.InvariantCulture);
        var y = int.Parse(coordinates[1], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(x, 44, 56);
        Assert.InRange(y, 44, 56);
        Assert.False(x == 50 && y == 50);
        runtime.KeyUp(KeymapTestKit.Vk("Space"), KeymapModifiers.None);
    }

    [Fact]
    public void Swipe_HoldDurationWaitsBeforeMoving()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "Q", "type": "swipe", "from": [0.5, 0.5], "to": [0.5, 0.8], "holdDuration": 100, "duration": 100, "steps": 2, "hold": false }]""",
            width: 100,
            height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("Q"), KeymapModifiers.None);
        Assert.Single(sink.Touches("Down"));
        Assert.Empty(sink.Touches("Move"));

        clock.Advance(99);
        runtime.Tick();
        Assert.Empty(sink.Touches("Move"));

        clock.Advance(1);
        runtime.Tick();
        Assert.Empty(sink.Touches("Move"));

        clock.Advance(50);
        runtime.Tick();
        Assert.Single(sink.Touches("Move"));
        Assert.Empty(sink.Touches("Up"));

        clock.Advance(50);
        runtime.Tick();
        Assert.Equal(2, sink.Touches("Move").Length);
        Assert.Single(sink.Touches("Up"));
    }

    [Fact]
    public void Joystick_SmoothingAndStrength_ApproachTarget()
    {
        var (runtime, sink, clock) = Create("""
        [{
          "type": "joystick", "at": [0.5, 0.5], "radius": [0.2, 0.2],
          "strength": 0.5, "smoothing": 50,
          "directions": { "up": "KeyW", "down": "KeyS", "left": "KeyA", "right": "KeyD" }
        }]
        """, width: 100, height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        Assert.Single(sink.Touches("Down"));
        Assert.Empty(sink.Touches("Move"));

        clock.Advance(25);
        runtime.Tick();
        Assert.Contains("50,45", sink.Touches("Move")[^1]);

        clock.Advance(25);
        runtime.Tick();
        Assert.Contains("50,40", sink.Touches("Move")[^1]);

        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        Assert.Single(sink.Touches("Up"));
    }

    [Fact]
    public void Joystick_HumanizedMoveIsSlowerSampledAndCurved()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "摇杆曲线",
          "canvas": { "mode": "normalized" },
          "randomOffset": true,
          "randomOffsetPixels": 8,
          "bindings": [
            {
              "type": "joystick", "at": [0.5, 0.5], "radius": 0.2,
              "strength": 1.0, "smoothing": 30,
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
            }
          ]
        }
        """);
        var sink = new RecordingInputSink();
        var clock = new TestClock();
        var runtime = new KeymapRuntime(sink, clock: clock.Read, random: new Random(1234));
        runtime.SetProfile(profile);
        runtime.SetFrameSize(1000, 500);

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None));
        Assert.Single(sink.Touches("Down"));

        for (var i = 0; i < 10; i++)
        {
            clock.Advance(4);
            runtime.Tick();
        }

        // A 100 px deflection at `smoothing: 30` used to finish in 30 ms. The humanized path
        // caps the speed, so after 40 ms it is still moving toward the target.
        var early = LastMovePoint(sink);
        Assert.InRange(early.Y, 170, 240);

        for (var i = 0; i < 30; i++)
        {
            clock.Advance(4);
            runtime.Tick();
        }

        var moves = sink.Touches("Move");
        Assert.True(moves.Length >= 10, $"expected multiple samples, got {moves.Length}");
        var points = moves.Select(ParseMovePoint).ToList();
        Assert.True(points[^1].Y < 165, "joystick should reach the target");

        // The pointer trace must not be a single straight segment from the centre to the target.
        var end = points[^1];
        const int startX = 500;
        const int startY = 250;
        var dx = end.X - startX;
        var dy = end.Y - startY;
        var length = Math.Sqrt(dx * dx + dy * dy);
        Assert.True(length > 50);
        var maxDeviation = points.Max(p =>
            Math.Abs((p.X - startX) * dy - (p.Y - startY) * dx) / length);
        Assert.True(maxDeviation > 2.0, $"path deviation was only {maxDeviation:0.0} px");

        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        runtime.ReleaseAll();
    }

    private static (int X, int Y) LastMovePoint(RecordingInputSink sink) =>
        ParseMovePoint(sink.Touches("Move")[^1]);

    private static (int X, int Y) ParseMovePoint(string move)
    {
        var parts = move.Split(' ')[3].Split(',');
        return (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
                int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Joystick_IsCircularOnNonSquareFrames()
    {
        var (runtime, sink, _) = Create("""
        [{
          "type": "joystick", "at": [0.5, 0.5], "radius": 0.2,
          "directions": { "up": "KeyW", "down": "KeyS", "left": "KeyA", "right": "KeyD" }
        }]
        """, width: 200, height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        // centre 100,50; circular radius = 0.2 * min(199, 99) = 20
        Assert.Contains("100,30", sink.Touches("Move")[^1]);

        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        runtime.KeyDown(KeymapTestKit.Vk("D"), KeymapModifiers.None);
        Assert.Contains("120,50", sink.Touches("Move")[^1]);
    }

    [Fact]
    public void Joystick_BoostDoublesUpDistanceOnly()
    {
        var (runtime, sink, _) = Create("""
        [{
          "type": "joystick", "at": [0.5, 0.5], "radius": 0.2,
          "strength": 1.0, "boostKey": "LeftShift",
          "directions": { "up": "KeyW", "down": "KeyS", "left": "KeyA", "right": "KeyD" }
        }]
        """, width: 100, height: 100);

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("LeftShift"), KeymapModifiers.Shift));
        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.Shift);
        Assert.Contains("50,10", sink.Touches("Move")[^1]); // 2 x radius above centre

        runtime.KeyUp(KeymapTestKit.Vk("LeftShift"), KeymapModifiers.None);
        Assert.Contains("50,30", sink.Touches("Move")[^1]); // back to 1 x radius

        runtime.KeyDown(KeymapTestKit.Vk("LeftShift"), KeymapModifiers.Shift);
        Assert.Contains("50,10", sink.Touches("Move")[^1]);

        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.Shift);
        runtime.KeyUp(KeymapTestKit.Vk("LeftShift"), KeymapModifiers.None);
        Assert.Single(sink.Touches("Up"));
    }

    [Fact]
    public void Joystick_BoostBeforeDirectionAndHorizontalIgnored()
    {
        var (runtime, sink, _) = Create("""
        [{
          "type": "joystick", "at": [0.5, 0.5], "radius": 0.2, "boostKey": "Shift",
          "directions": { "up": "KeyW", "down": "KeyS", "left": "KeyA", "right": "KeyD" }
        }]
        """, width: 100, height: 100);

        // Hold the boost first; the joystick must start boosted.
        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("RightShift"), KeymapModifiers.Shift));
        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.Shift);
        Assert.Contains("50,10", sink.Touches("Move")[^1]);

        // Boost only applies to Up, not to Right.
        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.Shift);
        runtime.KeyDown(KeymapTestKit.Vk("D"), KeymapModifiers.Shift);
        Assert.Contains("70,50", sink.Touches("Move")[^1]);

        runtime.KeyUp(KeymapTestKit.Vk("D"), KeymapModifiers.Shift);
        runtime.KeyUp(KeymapTestKit.Vk("RightShift"), KeymapModifiers.None);
    }

    [Fact]
    public void Joystick_BoostSurvivesFrameSizeChange()
    {
        var (runtime, sink, _) = Create("""
        [{
          "type": "joystick", "at": [0.5, 0.5], "radius": 0.2, "boostKey": "LeftShift",
          "directions": { "up": "KeyW", "down": "KeyS", "left": "KeyA", "right": "KeyD" }
        }]
        """, width: 100, height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("LeftShift"), KeymapModifiers.Shift);
        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.Shift);
        Assert.Contains("50,10", sink.Touches("Move")[^1]);

        // A resolution change releases the finger but the physical Shift is still down. The next
        // auto-repeat of W must start a boosted joystick again instead of silently using 1x.
        runtime.SetFrameSize(200, 100);
        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.Shift);
        Assert.Contains("100,10", sink.Touches("Move")[^1]);

        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.Shift);
        runtime.KeyUp(KeymapTestKit.Vk("LeftShift"), KeymapModifiers.None);
    }

    [Fact]
    public void Joystick_StrengthIsDistanceInRadiusMultiples()
    {
        var (runtime, sink, _) = Create("""
        [{
          "type": "joystick", "at": [0.5, 0.5], "radius": 0.2, "strength": 0.5,
          "directions": { "up": "KeyW", "down": "KeyS", "left": "KeyA", "right": "KeyD" }
        }]
        """, width: 100, height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        Assert.Contains("50,40", sink.Touches("Move")[^1]);
    }

    [Fact]
    public void MultipleKeys_CompileToOneButtonIndexedByEveryTrigger()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "id": "ok", "keys": ["F", "G"], "type": "tap", "at": [0.5, 0.5] }]
        """);

        var binding = Assert.Single(profile.Bindings);
        Assert.Equal("F/G", binding.KeyName);
        Assert.Equal("ok", binding.Id);
        Assert.True(profile.HasBindingsFor(KeymapTestKit.Vk("F")));
        Assert.True(profile.HasBindingsFor(KeymapTestKit.Vk("G")));
    }

    [Fact]
    public void Joystick_CompilesDirectionsAndIndexesFourKeys()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{
          "type": "joystick",
          "at": [0.15, 0.8],
          "radius": [0.1, 0.1],
          "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
        }]
        """);

        var binding = Assert.Single(profile.Bindings);
        Assert.Equal(KeymapActionKind.Joystick, binding.Action.Kind);
        Assert.Equal(4, binding.VirtualKeys.Count);
        Assert.Equal(4, binding.Action.Directions.Count);
        foreach (var key in new[] { "W", "A", "S", "D" })
        {
            Assert.True(profile.HasBindingsFor(KeymapTestKit.Vk(key)));
        }
    }

    [Fact]
    public void Joystick_WithoutDirections_IsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "bad stick",
          "bindings": [
            { "type": "joystick", "at": [0.15, 0.8] }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "bindings[0].directions");
    }

    [Fact]
    public void Fps_CompilesModeAndCursorTarget()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "key": "F9", "type": "fps", "mode": "hold", "cursorAt": [0.9, 0.1] }]
        """);

        var action = Assert.Single(profile.Bindings).Action;
        Assert.Equal(KeymapActionKind.Fps, action.Kind);
        Assert.True(action.FpsHold);
        Assert.Equal(0.9, action.CursorAt!.Value.X, 3);
        Assert.Equal(0.1, action.CursorAt!.Value.Y, 3);
    }

    [Fact]
    public void TapToggle_DefaultsCursorToAnchor()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "key": "B", "type": "tapToggle", "at": [0.9, 0.6] }]
        """);

        var action = Assert.Single(profile.Bindings).Action;
        Assert.Equal(KeymapActionKind.TapToggle, action.Kind);
        Assert.Equal(action.At, action.CursorAt);
    }

    [Fact]
    public void MouseTrigger_CompilesIntoBindingsByMouse()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "key": "MouseLeft", "type": "fire", "at": [0.9, 0.7] }]
        """);

        var binding = Assert.Single(profile.BindingsByMouse[PointerButton.Left]);
        Assert.Equal(KeymapActionKind.Fire, binding.Action.Kind);
        Assert.Empty(binding.VirtualKeys);
        Assert.Equal(PointerButton.Left, binding.MouseButton);
    }

    [Fact]
    public void UnknownMouseKeycode_IsRejectedWithPath()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "bad mouse",
          "bindings": [
            { "key": "MouseThumb", "type": "tap", "at": [0.5, 0.5] }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "bindings[0].key");
    }

    [Fact]
    public void MultiTap_ExpandsToATimedMacro()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "key": "R", "type": "multiTap", "at": [0.4, 0.4], "count": 3, "interval": 60, "duration": 20 }]
        """);

        var action = Assert.Single(profile.Bindings).Action;
        Assert.Equal(KeymapActionKind.Macro, action.Kind);
        Assert.Equal(5, action.MacroSteps.Count);
        Assert.Equal(60, action.MacroSteps[1].DelayMs);
        Assert.Equal(3, action.MacroSteps.Count(step => step.Action is not null));
    }

    [Fact]
    public void LookPad_PointerConflictIsValidated()
    {
        var conflict = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "pointer",
          "bindings": [
            { "key": "F9", "type": "fps", "at": [0.5, 0.5], "radius": 0.2, "pointer": 0 },
            { "key": "Z", "type": "lookPad", "at": [0.5, 0.5], "radius": [0.1, 0.1], "pointer": 0 }
          ]
        }
        """);

        Assert.False(conflict.IsValid);
        Assert.Contains(conflict.Issues, issue => issue.Path == "bindings[1].pointer");
    }

    [Fact]
    public void Joystick_MovesOneFingerAndNormalizesDiagonals()
    {
        var (runtime, sink, _) = Create("""
        [{
          "type": "joystick",
          "at": [0.5, 0.5],
          "radius": [0.2, 0.2],
          "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
        }]
        """, width: 100, height: 100);

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None));
        var down = Assert.Single(sink.Touches("Down"));
        Assert.Contains(" 50,50 ", down);
        Assert.Contains("50,30", Assert.Single(sink.Touches("Move")));

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("D"), KeymapModifiers.None));
        var diagonal = sink.Touches("Move")[^1];
        Assert.Contains("64,36", diagonal);
        Assert.Equal(1, runtime.ActivePointers);

        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        Assert.Contains("70,50", sink.Touches("Move")[^1]);
        runtime.KeyUp(KeymapTestKit.Vk("D"), KeymapModifiers.None);

        Assert.Single(sink.Touches("Up"));
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void Fps_ToggleHidesCursorAndReleasesOnSecondPress()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "F9", "type": "fps", "cursorAt": [0.8, 0.2] }]""");

        var key = KeymapTestKit.Vk("F9");
        Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
        Assert.True(runtime.IsLooking);
        Assert.True(runtime.IsFpsMode);
        Assert.False(runtime.IsFpsHoldMode);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 0 500,250", StringComparison.Ordinal));

        Assert.True(runtime.AddLookDelta(10, 0));
        clock.Advance(8);
        runtime.Tick();
        Assert.Contains(sink.Events, e => e.StartsWith("touch Move 0 ", StringComparison.Ordinal));

        runtime.KeyUp(key, KeymapModifiers.None);
        KeymapPoint? cursor = null;
        runtime.CursorPlacementRequested += point => cursor = point;

        Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
        Assert.False(runtime.IsLooking);
        Assert.False(runtime.IsFpsMode);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up 0 ", StringComparison.Ordinal));
        Assert.Equal(new KeymapPoint(0.8, 0.2), cursor);
    }

    [Fact]
    public void Fps_HoldReportsHoldModeUntilTheTriggerIsReleased()
    {
        var (runtime, _, _) = Create(
            """[{ "key": "F9", "type": "fps", "mode": "hold" }]""");

        var key = KeymapTestKit.Vk("F9");
        Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
        Assert.True(runtime.IsFpsMode);
        Assert.True(runtime.IsFpsHoldMode);

        runtime.KeyUp(key, KeymapModifiers.None);
        Assert.False(runtime.IsFpsMode);
        Assert.False(runtime.IsFpsHoldMode);
    }

    [Fact]
    public void FpsWithoutMouseLook_StillReservesPointerZero()
    {
        var (runtime, sink, _) = Create("""
        [
          { "key": "F9", "type": "fps" },
          { "key": "Space", "type": "tap", "at": [0.5, 0.5] }
        ]
        """);

        var fpsKey = KeymapTestKit.Vk("F9");
        runtime.KeyDown(fpsKey, KeymapModifiers.None);
        Assert.True(runtime.IsLooking);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 0 ", StringComparison.Ordinal));

        runtime.KeyDown(KeymapTestKit.Vk("Space"), KeymapModifiers.None);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 1 ", StringComparison.Ordinal));
        runtime.KeyUp(KeymapTestKit.Vk("Space"), KeymapModifiers.None);
        runtime.KeyUp(fpsKey, KeymapModifiers.None);
    }

    [Fact]
    public void TapToggle_TapsBeforeLeavingFpsAndPlacesCursor()
    {
        var (runtime, sink, clock) = Create("""
        [
          { "key": "F9", "type": "fps" },
          { "key": "B", "type": "tapToggle", "at": [0.9, 0.6], "cursorAt": [0.88, 0.58], "duration": 40 }
        ]
        """);

        var fpsKey = KeymapTestKit.Vk("F9");
        runtime.KeyDown(fpsKey, KeymapModifiers.None);
        runtime.KeyUp(fpsKey, KeymapModifiers.None);
        Assert.True(runtime.IsFpsMode);

        KeymapPoint? cursor = null;
        runtime.CursorPlacementRequested += point => cursor = point;

        var tapKey = KeymapTestKit.Vk("B");
        runtime.KeyDown(tapKey, KeymapModifiers.None);
        runtime.KeyUp(tapKey, KeymapModifiers.None);
        clock.Advance(40);
        runtime.Tick();

        Assert.False(runtime.IsFpsMode);
        Assert.False(runtime.IsLooking);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up 0 ", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 1 899,299", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up 1 899,299", StringComparison.Ordinal));
        Assert.Equal(new KeymapPoint(0.88, 0.58), cursor);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void TapToggle_EnteringFpsPressesTheCameraOnFirstMovement()
    {
        var (runtime, sink, clock) = Create("""
        [
          { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
          { "key": "M", "type": "tapToggle", "at": [0.9, 0.1], "duration": 40 }
        ]
        """);

        var tapKey = KeymapTestKit.Vk("M");
        runtime.KeyDown(tapKey, KeymapModifiers.None);
        runtime.KeyUp(tapKey, KeymapModifiers.None);
        clock.Advance(40);
        runtime.Tick();

        // FPS is active immediately (so the host cursor is captured), but the camera finger has not
        // been pressed yet: the map/backpack screen transition may still swallow a touch DOWN.
        Assert.True(runtime.IsFpsMode);
        Assert.True(runtime.IsLooking);
        Assert.DoesNotContain(sink.Events, e => e.StartsWith("touch Down 0 ", StringComparison.Ordinal));

        // The first real mouse movement presses the finger at the camera centre and moves it in the
        // same flush; the result is one Down + one Move, not a lost Move without a Down.
        clock.Advance(120);
        Assert.True(runtime.AddLookDelta(10, 0));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 0 500,250", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Move 0 510,250", StringComparison.Ordinal));

        runtime.KeyDown(tapKey, KeymapModifiers.None);
        runtime.KeyUp(tapKey, KeymapModifiers.None);
        clock.Advance(40);
        runtime.Tick();
        Assert.False(runtime.IsFpsMode);
        Assert.False(runtime.IsLooking);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up 0 ", StringComparison.Ordinal));
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void TapToggle_ReentersFpsDeferredAfterClosingTheScreen()
    {
        var (runtime, sink, clock) = Create("""
        [
          { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
          { "key": "M", "type": "tapToggle", "at": [0.9, 0.1], "duration": 40 }
        ]
        """);

        ToggleFps(runtime);
        Assert.True(runtime.IsFpsMode);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 0 500,250", StringComparison.Ordinal));

        var tapKey = KeymapTestKit.Vk("M");
        runtime.KeyDown(tapKey, KeymapModifiers.None);
        runtime.KeyUp(tapKey, KeymapModifiers.None);
        clock.Advance(40);
        runtime.Tick();
        Assert.False(runtime.IsFpsMode);
        var upsAfterExit = sink.Touches("Up").Length;
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up 0 ", StringComparison.Ordinal));

        // Pressing M again closes the screen and returns to FPS; the camera DOWN is deferred until
        // the player moves, so the map close transition cannot swallow it.
        runtime.KeyDown(tapKey, KeymapModifiers.None);
        runtime.KeyUp(tapKey, KeymapModifiers.None);
        clock.Advance(40);
        runtime.Tick();
        Assert.True(runtime.IsFpsMode);
        Assert.True(runtime.IsLooking);
        var downsBeforeMove = sink.Touches("Down").Length;

        clock.Advance(120);
        Assert.True(runtime.AddLookDelta(10, 0));
        Assert.Equal(downsBeforeMove + 1, sink.Touches("Down").Length);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 0 500,250", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Move 0 510,250", StringComparison.Ordinal));
        Assert.True(upsAfterExit >= 1);

        runtime.ReleaseAll();
    }

    [Fact]
    public void TapToggle_DeferredFpsStillStopsLookingOnExit()
    {
        var (runtime, sink, clock) = Create("""
        [
          { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
          { "key": "M", "type": "tapToggle", "at": [0.9, 0.1], "duration": 40 }
        ]
        """);
        var lookStates = new List<bool>();
        runtime.LookStateChanged += lookStates.Add;

        var tapKey = KeymapTestKit.Vk("M");
        runtime.KeyDown(tapKey, KeymapModifiers.None);
        runtime.KeyUp(tapKey, KeymapModifiers.None);
        clock.Advance(40);
        runtime.Tick();
        Assert.Equal(new[] { true }, lookStates);
        Assert.True(runtime.IsLooking);

        // Exit before the first mouse movement: no camera finger was ever pressed, but the host
        // must still receive LookStateChanged(false) or the cursor would stay captured forever.
        runtime.KeyDown(tapKey, KeymapModifiers.None);
        runtime.KeyUp(tapKey, KeymapModifiers.None);
        clock.Advance(40);
        runtime.Tick();
        Assert.Equal(new[] { true, false }, lookStates);
        Assert.False(runtime.IsLooking);
        Assert.False(runtime.IsFpsMode);
        Assert.DoesNotContain(sink.Events, e => e.StartsWith("touch Down 0 ", StringComparison.Ordinal));
        Assert.DoesNotContain(sink.Events, e => e.StartsWith("touch Up 0 ", StringComparison.Ordinal));
    }

    [Fact]
    public void TapToggle_WithoutCursorAt_PlacesCursorAtAnchor()
    {
        var (runtime, _, clock) = Create("""
        [
          { "key": "F9", "type": "fps" },
          { "key": "B", "type": "tapToggle", "at": [0.9, 0.6], "duration": 40 }
        ]
        """);

        var fpsKey = KeymapTestKit.Vk("F9");
        runtime.KeyDown(fpsKey, KeymapModifiers.None);
        runtime.KeyUp(fpsKey, KeymapModifiers.None);
        Assert.True(runtime.IsFpsMode);

        KeymapPoint? cursor = null;
        runtime.CursorPlacementRequested += point => cursor = point;

        var tapKey = KeymapTestKit.Vk("B");
        runtime.KeyDown(tapKey, KeymapModifiers.None);
        runtime.KeyUp(tapKey, KeymapModifiers.None);
        clock.Advance(40);
        runtime.Tick();

        Assert.False(runtime.IsFpsMode);
        Assert.False(runtime.IsLooking);
        Assert.Equal(new KeymapPoint(0.9, 0.6), cursor);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void Fire_RequiresFpsMode()
    {
        var (runtime, sink, _) = Create(
            """[{ "key": "MouseLeft", "type": "fire", "at": [0.9, 0.7] }]""");

        // Outside FPS the press is not consumed, so the app can fall back to a native left click.
        Assert.False(runtime.MouseDown(PointerButton.Left, 900, 350));
        Assert.False(runtime.MouseUp(PointerButton.Left, 900, 350));

        Assert.Empty(sink.Touches("Down"));
        Assert.False(runtime.IsLooking);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void Fire_HoldsTouchAndCameraWithTwoFingers()
    {
        var (runtime, sink, _) = Create(
            """
            [
              { "key": "F9", "type": "fps" },
              { "key": "MouseLeft", "type": "fire", "at": [0.9, 0.7] }
            ]
            """);

        runtime.KeyDown(KeymapTestKit.Vk("F9"), KeymapModifiers.None);
        Assert.True(runtime.IsFpsMode);
        runtime.KeyUp(KeymapTestKit.Vk("F9"), KeymapModifiers.None);

        Assert.True(runtime.MouseDown(PointerButton.Left, 900, 350));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 1 899,349", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 0 500,250", StringComparison.Ordinal));
        Assert.True(runtime.IsLooking);
        Assert.Equal(1, runtime.ActivePointers);

        Assert.True(runtime.MouseUp(PointerButton.Left, 900, 350));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up 1 ", StringComparison.Ordinal));
        Assert.True(runtime.IsLooking); // FPS keeps the camera lease.
        Assert.True(runtime.IsFpsMode);

        runtime.KeyDown(KeymapTestKit.Vk("F9"), KeymapModifiers.None);
        runtime.KeyUp(KeymapTestKit.Vk("F9"), KeymapModifiers.None);
        Assert.False(runtime.IsLooking);
        Assert.False(runtime.IsFpsMode);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void Fire_ReleasesWhenFpsModeEnds()
    {
        var (runtime, sink, _) = Create(
            """
            [
              { "key": "F9", "type": "fps" },
              { "key": "MouseLeft", "type": "fire", "at": [0.9, 0.7] }
            ]
            """);

        var fps = KeymapTestKit.Vk("F9");
        runtime.KeyDown(fps, KeymapModifiers.None);
        runtime.KeyUp(fps, KeymapModifiers.None);
        runtime.MouseDown(PointerButton.Left, 900, 350);
        Assert.Equal(1, runtime.ActivePointers);

        runtime.KeyDown(fps, KeymapModifiers.None); // toggle FPS off while fire is still held
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up 1 ", StringComparison.Ordinal));
        Assert.False(runtime.IsLooking);
        Assert.False(runtime.IsFpsMode);
        Assert.Equal(0, runtime.ActivePointers);

        runtime.KeyUp(fps, KeymapModifiers.None);
        runtime.MouseUp(PointerButton.Left, 900, 350);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void DoubleTap_TapsOnPressAndAgainOnRelease()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "V", "type": "doubleTap", "at": [0.5, 0.5], "duration": 20, "interval": 50 }]""",
            width: 100,
            height: 100);

        var key = KeymapTestKit.Vk("V");
        runtime.KeyDown(key, KeymapModifiers.None);
        Assert.Single(sink.Touches("Down"));

        clock.Advance(20);
        runtime.Tick();
        Assert.Single(sink.Touches("Up"));

        clock.Advance(10);
        runtime.KeyUp(key, KeymapModifiers.None);
        clock.Advance(50);
        runtime.Tick();
        Assert.Equal(2, sink.Touches("Down").Length);

        clock.Advance(20);
        runtime.Tick();
        Assert.Equal(2, sink.Touches("Up").Length);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void LookPad_RequiresFpsMode()
    {
        var (runtime, sink, _) = Create(
            """[{ "key": "X", "type": "lookPad", "at": [0.7, 0.5], "radius": [0.1, 0.1] }]""");

        // Outside FPS mode the trigger is still consumed (it belongs to the profile) but no camera
        // finger is pressed and the host cursor stays untouched.
        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("X"), KeymapModifiers.None));
        Assert.False(runtime.IsLooking);
        Assert.Empty(sink.Events);
        Assert.True(runtime.KeyUp(KeymapTestKit.Vk("X"), KeymapModifiers.None));

        // A mouse-bound lookPad also declines the press so the native fallback still works.
        var (mouseRuntime, mouseSink, _) = Create(
            """[{ "key": "MouseMiddle", "type": "lookPad", "at": [0.7, 0.5], "radius": [0.1, 0.1] }]""");
        Assert.False(mouseRuntime.MouseDown(PointerButton.Middle, 700, 250));
        Assert.False(mouseRuntime.IsLooking);
        Assert.Empty(mouseSink.Events);
    }

    [Fact]
    public void LookPad_StartsAtAnchorAndDragsTheCamera()
    {
        var (runtime, sink, clock) = Create(
            """
            [
              { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
              { "key": "X", "type": "lookPad", "at": [0.7, 0.5], "radius": [0.1, 0.1] }
            ]
            """);

        ToggleFps(runtime);
        Assert.True(runtime.IsFpsMode);

        var key = KeymapTestKit.Vk("X");
        Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
        Assert.True(runtime.IsLooking);
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 1 699,250", StringComparison.Ordinal));

        Assert.True(runtime.AddLookDelta(10, 0));
        clock.Advance(8);
        runtime.Tick();
        Assert.Contains(sink.Events, e => e.StartsWith("touch Move 1 709,250", StringComparison.Ordinal));

        runtime.KeyUp(key, KeymapModifiers.None);
        Assert.True(runtime.IsFpsMode);
        Assert.True(runtime.IsLooking); // The FPS camera lease keeps looking.
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up 1 ", StringComparison.Ordinal));
        // Only the reserved FPS look pointer remains, and reserved pointers are not action pointers.
        Assert.Equal(0, runtime.ActivePointers);

        ToggleFps(runtime);
        Assert.False(runtime.IsFpsMode);
        Assert.False(runtime.IsLooking);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void LookPad_ClampsAtTheEdgeAndKeepsTheHold()
    {
        var (runtime, sink, clock) = Create(
            """
            [
              { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
              { "key": "X", "type": "lookPad", "at": [0.5, 0.5], "radius": [0.1, 0.1] }
            ]
            """);

        ToggleFps(runtime);
        var key = KeymapTestKit.Vk("X");
        Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
        Assert.Equal(2, sink.Touches("Down").Length); // FPS camera + lookPad finger.

        // Push far past the circle in two batches. Clamp must keep the finger down (no UP/DOWN
        // cycle) and must not keep sending MOVEs at the same clamped pixel.
        runtime.AddLookDelta(1_000, 0);
        clock.Advance(8);
        runtime.Tick();
        runtime.AddLookDelta(1_000, 0);
        clock.Advance(8);
        runtime.Tick();

        Assert.Equal(2, sink.Touches("Down").Length);
        Assert.Empty(sink.Touches("Up"));
        Assert.True(runtime.IsLooking);
        var moves = sink.Touches("Move");
        Assert.NotEmpty(moves);
        Assert.Contains("touch Move 1 600,250", moves[^1]);

        runtime.KeyUp(key, KeymapModifiers.None);
        Assert.Single(sink.Touches("Up")); // lookPad released, FPS camera still held.
        Assert.Contains("touch Up 1 ", sink.Touches("Up")[0]);
        Assert.True(runtime.IsFpsMode);
        ToggleFps(runtime);
        Assert.Equal(2, sink.Touches("Up").Length); // FPS camera released.
        Assert.False(runtime.IsLooking);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void LookPad_InvertYFlipsTheVerticalDrag()
    {
        var (runtime, sink, _) = Create(
            """
            [
              { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
              { "key": "X", "type": "lookPad", "at": [0.5, 0.5], "radius": [0.1, 0.1], "invertY": true }
            ]
            """);

        ToggleFps(runtime);
        var key = KeymapTestKit.Vk("X");
        Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
        Assert.True(runtime.AddLookDelta(0, 10));

        // Clamp circle centre is (500,250); an inverted +10 raw Y must move the finger up.
        Assert.Contains("500,240", Assert.Single(sink.Touches("Move")));

        runtime.KeyUp(key, KeymapModifiers.None);
        Assert.True(runtime.IsFpsMode);
        ToggleFps(runtime);
        Assert.False(runtime.IsLooking);
    }

    [Fact]
    public void LookPad_ReleaseWithoutMovement_EmitsNoSyntheticMove()
    {
        var (runtime, sink, _) = Create(
            """
            [
              { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
              { "key": "X", "type": "lookPad", "at": [0.5, 0.5], "radius": [0.1, 0.1] }
            ]
            """);

        ToggleFps(runtime);
        var key = KeymapTestKit.Vk("X");
        Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
        Assert.True(runtime.KeyUp(key, KeymapModifiers.None));

        Assert.Equal(2, sink.Touches("Down").Length);
        Assert.Single(sink.Touches("Up")); // lookPad lifted; the FPS camera finger stayed down.
        Assert.Contains("touch Up 1 ", sink.Touches("Up")[0]);
        // Hold-style pad: a DOWN+UP without movement must not be turned into a 32 px guard drag
        // (which could leave the configured radius and even reach the screen edge).
        Assert.Empty(sink.Touches("Move"));

        ToggleFps(runtime);
        Assert.Equal(2, sink.Touches("Up").Length);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void LookPad_IdleMovementGap_KeepsTheHeldFingerDown()
    {
        var (runtime, sink, clock) = Create(
            """
            [
              { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
              { "key": "X", "type": "lookPad", "at": [0.7, 0.5], "radius": [0.1, 0.1] }
            ]
            """);

        ToggleFps(runtime);
        var key = KeymapTestKit.Vk("X");
        Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
        Assert.True(runtime.AddLookDelta(10, 0));

        // The lookPad finger holds an on-screen button. Pausing the mouse and moving again must not
        // lift it: the UP would end the hold, and the new DOWN would land where the drag stopped
        // instead of on the anchor.
        clock.Advance(KeymapRuntime.LookRebaseIdleMs);
        Assert.True(runtime.AddLookDelta(10, 0));

        Assert.Equal(2, sink.Touches("Down").Length); // FPS camera + lookPad finger.
        Assert.Empty(sink.Touches("Up"));
        Assert.Contains(sink.Touches("Move"), e => e.StartsWith("touch Move 1 719,250", StringComparison.Ordinal));
        Assert.True(runtime.IsLooking);

        runtime.KeyUp(key, KeymapModifiers.None);
        Assert.Single(sink.Touches("Up")); // Only the lookPad key release lifts its finger.
        Assert.True(runtime.IsFpsMode);
        ToggleFps(runtime);
        Assert.Equal(2, sink.Touches("Up").Length);
        Assert.False(runtime.IsLooking);
    }

    [Fact]
    public void FpsCamera_RebasesAtTheCentreAfterLookPadRelease()
    {
        var (runtime, sink, clock) = Create(
            """
            [
              { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
              { "key": "X", "type": "lookPad", "at": [0.7, 0.5], "radius": [0.1, 0.1] }
            ]
            """);

        ToggleFps(runtime);
        // Put the camera finger off-centre first; the rebase must not press again there.
        Assert.True(runtime.AddLookDelta(100, 0));
        var key = KeymapTestKit.Vk("X");
        Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
        Assert.True(runtime.KeyUp(key, KeymapModifiers.None));

        // Once the pad is gone the FPS camera finger still recovers from an idle gap. It is lifted
        // where the drag stopped and pressed again at the camera centre, so the fresh touch-down
        // cannot land on an on-screen control that sits under the stopped finger.
        clock.Advance(KeymapRuntime.LookRebaseIdleMs);
        Assert.True(runtime.AddLookDelta(10, 0));

        Assert.Equal(3, sink.Touches("Down").Length); // camera, lookPad, re-pressed camera.
        Assert.Equal(2, sink.Touches("Up").Length);   // lookPad release, camera rebase.
        Assert.Contains(sink.Touches("Up"), e => e.StartsWith("touch Up 0 600,250", StringComparison.Ordinal));
        Assert.Contains(sink.Touches("Down"), e => e.StartsWith("touch Down 0 500,250", StringComparison.Ordinal));
        // The movement continues from the centre, so the injected delta (camera rotation) is unchanged.
        Assert.Contains(sink.Touches("Move"), e => e.StartsWith("touch Move 0 510,250", StringComparison.Ordinal));

        ToggleFps(runtime);
        Assert.False(runtime.IsLooking);
    }

    [Fact]
    public void TapToggleOnlyProfile_ReservesPointerZeroForTheCamera()
    {
        var (runtime, sink, clock) = Create("""
        [
          { "key": "M", "type": "tapToggle", "at": [0.9, 0.1], "duration": 40 },
          { "key": "X", "type": "lookPad", "at": [0.7, 0.5], "radius": [0.1, 0.1] }
        ]
        """);

        // Even without an fps button, tapToggle can enter FPS and uses the reserved camera pointer.
        Assert.Equal(0, runtime.Profile!.LookPointer);

        var tapKey = KeymapTestKit.Vk("M");
        runtime.KeyDown(tapKey, KeymapModifiers.None);
        runtime.KeyUp(tapKey, KeymapModifiers.None);
        clock.Advance(40);
        runtime.Tick();
        Assert.True(runtime.IsFpsMode);

        var padKey = KeymapTestKit.Vk("X");
        Assert.True(runtime.KeyDown(padKey, KeymapModifiers.None));
        // The camera pointer is reserved, so the lookPad uses the next free pointer.
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 1 699,250", StringComparison.Ordinal));
        Assert.True(runtime.KeyUp(padKey, KeymapModifiers.None));
        Assert.True(runtime.IsFpsMode);

        // The deferred FPS camera still presses pointer 0 on the first movement.
        Assert.True(runtime.AddLookDelta(10, 0));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 0 500,250", StringComparison.Ordinal));

        runtime.ReleaseAll();
    }

    [Fact]
    public void LookPad_ReleasesWhenFpsModeEnds()
    {
        var (runtime, sink, _) = Create(
            """
            [
              { "key": "F9", "type": "fps", "at": [0.5, 0.5] },
              { "key": "X", "type": "lookPad", "at": [0.7, 0.5], "radius": [0.1, 0.1] }
            ]
            """);

        ToggleFps(runtime);
        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("X"), KeymapModifiers.None));
        Assert.Equal(2, sink.Touches("Down").Length);

        // Exiting FPS must lift the lookPad finger immediately (like a held fire button), not wait
        // for the still-held trigger key to be released.
        ToggleFps(runtime);
        Assert.False(runtime.IsFpsMode);
        Assert.False(runtime.IsLooking);
        Assert.Equal(2, sink.Touches("Up").Length);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void LookFlush_IsEventDrivenButAtMostEveryFourMilliseconds()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "F8", "type": "fps", "at": [0.5, 0.5], "radius": [0.2, 0.26] }]""");

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("F8"), KeymapModifiers.None));

        // The clock starts at 1000, so the first raw report flushes without waiting for Tick.
        // A 4 px delta is below the 6 px sub-step so exactly one MOVE is emitted per batch.
        Assert.True(runtime.AddLookDelta(4, 0));
        Assert.Single(sink.Touches("Move"));

        // A second report inside the same millisecond is accumulated, not injected.
        Assert.True(runtime.AddLookDelta(2, 0));
        Assert.Single(sink.Touches("Move"));

        clock.Advance(MouseLookOptions.TargetFlushIntervalMs);
        Assert.True(runtime.AddLookDelta(2, 0));
        Assert.Equal(2, sink.Touches("Move").Length);
    }

    [Fact]
    public void Fps_RePressesTheCameraAfterAnIdleMovementGap()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "F8", "type": "fps", "at": [0.5, 0.5], "radius": [0.2, 0.26] }]""");

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("F8"), KeymapModifiers.None));
        Assert.True(runtime.AddLookDelta(10, 0));
        clock.Advance(100);
        Assert.True(runtime.AddLookDelta(10, 0));
        Assert.Single(sink.Touches("Down"));
        Assert.Equal(2, sink.Touches("Move").Length);

        // Touching the phone screen physically makes Android cancel the injected gesture. The
        // next movement after a pause must lift the camera and press it again at the camera
        // centre, never where the drag stopped: an on-screen control under that point would fire
        // on the fresh DOWN. The movement continues from the centre, so the injected delta is
        // unchanged.
        clock.Advance(KeymapRuntime.LookRebaseIdleMs);
        Assert.True(runtime.AddLookDelta(10, 0));

        var downs = sink.Touches("Down");
        Assert.Equal(2, downs.Length);
        Assert.Contains("touch Down 0 500,250", downs[1]);
        Assert.Contains(sink.Touches("Up"), e => e.StartsWith("touch Up 0 520,250", StringComparison.Ordinal));
        Assert.Contains(sink.Touches("Move"), e => e.StartsWith("touch Move 0 510,250", StringComparison.Ordinal));

        Assert.True(runtime.KeyUp(KeymapTestKit.Vk("F8"), KeymapModifiers.None));
        runtime.ReleaseAll();
    }

    [Fact]
    public void Fps_ImmediateFirstMovementDoesNotAddASecondPress()
    {
        var (runtime, sink, _) = Create(
            """[{ "key": "F8", "type": "fps", "at": [0.5, 0.5], "radius": [0.2, 0.26] }]""");

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("F8"), KeymapModifiers.None));
        Assert.True(runtime.AddLookDelta(10, 0));

        // The lease was just acquired, so this is the same gesture rather than a resume.
        Assert.Single(sink.Touches("Down"));
        Assert.Single(sink.Touches("Move"));

        runtime.ReleaseAll();
    }

    [Fact]
    public void AliasTrigger_IsConsumedWithoutStartingASecondAction()
    {
        var (runtime, sink, _) = Create(
            """[{ "keys": ["F", "G"], "type": "tap", "at": [0.5, 0.5], "hold": true }]""");

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("F"), KeymapModifiers.None));
        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("G"), KeymapModifiers.None));
        Assert.Single(sink.Touches("Down"));

        Assert.True(runtime.KeyUp(KeymapTestKit.Vk("G"), KeymapModifiers.None));
        Assert.Empty(sink.Touches("Up"));
        Assert.True(runtime.KeyUp(KeymapTestKit.Vk("F"), KeymapModifiers.None));
        Assert.Single(sink.Touches("Up"));
    }

    [Fact]
    public void ImeProcessKeySentinel_DoesNotMatchAKeymapBinding()
    {
        // A legacy IMM32 IME can leave VK_PROCESSKEY (0xE5) in the WPF event. It must never be
        // interpreted as a trigger (doing so silently swallowed the real key).
        var (runtime, sink, _) = Create(
            """[{ "key": "W", "type": "tap", "at": [0.5, 0.5] }]""");

        Assert.False(runtime.KeyDown(0xE5, KeymapModifiers.None));
        Assert.False(runtime.KeyUp(0xE5, KeymapModifiers.None));
        Assert.Empty(sink.Events);
    }

    [Fact]
    public void MouseTapTrigger_GoesThroughMouseDispatch()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "MouseLeft", "type": "tap", "at": [0.5, 0.5], "duration": 30 }]""");

        Assert.True(runtime.MouseDown(PointerButton.Left, 500, 250));
        Assert.Single(sink.Touches("Down"));

        clock.Advance(30);
        runtime.Tick();
        Assert.Empty(sink.Touches("Up"));

        Assert.True(runtime.MouseUp(PointerButton.Left, 500, 250));
        Assert.Single(sink.Touches("Up"));
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void ReleaseAll_StopsJoystickAndHeldTaps()
    {
        var (runtime, sink, _) = Create("""
        [
          { "type": "joystick", "at": [0.2, 0.8], "radius": [0.1, 0.1],
            "directions": { "up": "W", "down": "S", "left": "A", "right": "D" } },
          { "key": "F1", "type": "tap", "at": [0.4, 0.4], "hold": true },
          { "key": "F2", "type": "tap", "at": [0.5, 0.5], "hold": true },
          { "key": "F3", "type": "tap", "at": [0.6, 0.6], "hold": true }
        ]
        """, width: 100, height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        runtime.KeyDown(KeymapTestKit.Vk("F1"), KeymapModifiers.None);
        runtime.KeyDown(KeymapTestKit.Vk("F2"), KeymapModifiers.None);
        runtime.KeyDown(KeymapTestKit.Vk("F3"), KeymapModifiers.None);
        Assert.Equal(4, runtime.ActivePointers);

        runtime.ReleaseAll();
        Assert.Equal(0, runtime.ActivePointers);
        Assert.Equal(4, sink.Touches("Up").Length);
        Assert.False(runtime.IsLooking);
    }

    [Fact]
    public void MultiTap_RunsConfiguredNumberOfTaps()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "R", "type": "multiTap", "at": [0.5, 0.5], "count": 3, "interval": 50, "duration": 20 }]""",
            width: 100,
            height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("R"), KeymapModifiers.None);
        for (var i = 0; i < 15; i++)
        {
            clock.Advance(10);
            runtime.Tick();
        }

        Assert.Equal(3, sink.Touches("Down").Length);
        Assert.Equal(3, sink.Touches("Up").Length);
        Assert.Equal(0, runtime.ActivePointers);
    }
}
