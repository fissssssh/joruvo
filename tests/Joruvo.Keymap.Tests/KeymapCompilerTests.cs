using Joruvo.Input;

namespace Joruvo.Keymap.Tests;

public sealed class KeymapCompilerTests
{
    [Fact]
    public void AbsoluteCanvas_ConvertsToNormalizedCoordinates()
    {
        const string json = """
        {
          "version": 1,
          "name": "absolute",
          "canvas": { "mode": "absolute", "width": 1920, "height": 1080 },
          "bindings": [
            { "key": "F", "type": "tap", "at": [960, 540], "duration": 50 }
          ]
        }
        """;

        var profile = KeymapTestKit.Compile(json);
        var tap = Assert.Single(profile.Bindings).Action;

        Assert.Equal(0.5, tap.At!.Value.X, 3);
        Assert.Equal(0.5, tap.At!.Value.Y, 3);
    }

    [Fact]
    public void Box_IsNormalizedAndKeptOnTheCompiledBinding()
    {
        const string json = """
        {
          "version": 1,
          "name": "box",
          "canvas": { "mode": "absolute", "width": 1920, "height": 1080 },
          "bindings": [
            { "key": "F", "type": "tap", "at": [960, 540], "box": [192, 54] }
          ]
        }
        """;

        var profile = KeymapTestKit.Compile(json);
        var binding = Assert.Single(profile.Bindings);

        Assert.NotNull(binding.Box);
        Assert.Equal(0.1, binding.Box!.Value.X, 3);
        Assert.Equal(0.05, binding.Box.Value.Y, 3);

        var overlay = Assert.Single(KeymapOverlayBuilder.Build(profile));
        Assert.Equal(0.1, overlay.Width, 3);
        Assert.Equal(0.05, overlay.Height, 3);
        Assert.True(overlay.HasBox);
    }

    [Fact]
    public void NonPositiveBox_IsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "bad box",
          "bindings": [
            { "key": "F", "type": "tap", "at": [0.1, 0.1], "box": [0, 0.1] }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "bindings[0].box");
    }

    [Fact]
    public void UnknownKey_IsReportedWithPath()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "bad key",
          "bindings": [
            { "key": "NotAKey", "type": "tap", "at": [0.1, 0.1] }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "bindings[0].key");
    }

    [Fact]
    public void MissingCoordinate_IsReported()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "no point",
          "bindings": [
            { "key": "F", "type": "tap" }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "bindings[0].at");
    }

    [Fact]
    public void OutOfRangeCoordinate_IsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "far away",
          "bindings": [
            { "key": "F", "type": "tap", "at": [12.0, 0.5] }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "bindings[0].at");
    }

    [Fact]
    public void DuplicateBinding_IsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "duplicate",
          "bindings": [
            { "key": "F", "type": "tap", "at": [0.1, 0.1] },
            { "key": "F", "type": "tap", "at": [0.2, 0.2] }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("重复绑定", StringComparison.Ordinal));
    }

    [Fact]
    public void SameKeyWithDifferentWhenModifiers_IsAllowed()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "when",
          "bindings": [
            { "key": "F", "type": "tap", "at": [0.1, 0.1] },
            { "key": "F", "type": "tap", "at": [0.2, 0.2], "when": "shift" }
          ]
        }
        """);

        Assert.Equal(2, profile.BindingCount);
    }

    [Fact]
    public void WhenCondition_IsParsed()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "when",
          "bindings": [
            { "key": "F", "type": "tap", "at": [0.2, 0.2], "when": "shift+ctrl" }
          ]
        }
        """);

        var binding = Assert.Single(profile.Bindings);
        Assert.Equal(KeymapModifiers.Shift | KeymapModifiers.Control, binding.When.Modifiers);
    }

    [Fact]
    public void UnknownWhenPart_IsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "when",
          "bindings": [
            { "key": "F", "type": "tap", "at": [0.2, 0.2], "when": "hyper" }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "bindings[0].when");
    }

    [Fact]
    public void MacroSteps_AreFlattenedWithWaits()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "macro",
          "bindings": [
            {
              "key": "1",
              "type": "macro",
              "steps": [
                { "type": "tap", "at": [0.1, 0.1], "duration": 20 },
                { "wait": 120 },
                { "type": "macro", "steps": [
                  { "type": "tap", "at": [0.2, 0.2], "duration": 20 },
                  { "wait": 30 },
                  { "type": "tap", "at": [0.3, 0.3], "duration": 20 }
                ]}
              ]
            }
          ]
        }
        """);

        var action = Assert.Single(profile.Bindings).Action;
        Assert.Equal(KeymapActionKind.Macro, action.Kind);
        Assert.Equal(5, action.MacroSteps.Count);
        Assert.Equal(120, action.MacroSteps[1].DelayMs);
        Assert.Null(action.MacroSteps[1].Action);
        Assert.Equal(30, action.MacroSteps[3].DelayMs);
    }

    [Fact]
    public void MacroTooDeep_IsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "deep",
          "bindings": [
            { "key": "1", "type": "macro", "steps": [
              { "type": "macro", "steps": [
                { "type": "macro", "steps": [
                  { "type": "macro", "steps": [
                    { "type": "tap", "at": [0.5, 0.5] }
                  ]}
                ]}
              ]}
            ]}
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("嵌套", StringComparison.Ordinal));
    }

    [Fact]
    public void MacroSteps_CannotHold()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "macro hold",
          "bindings": [
            { "key": "1", "type": "macro", "steps": [
              { "type": "tap", "at": [0.5, 0.5], "duration": 20, "hold": true }
            ]}
          ]
        }
        """);

        var action = Assert.Single(profile.Bindings).Action;
        Assert.False(action.MacroSteps[0].Action!.Hold);
    }

    [Fact]
    public void MouseLookReservesPointer()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "conflict",
          "mouse": {
            "right": { "type": "mouseLook", "pointer": 0 }
          },
          "bindings": [
            { "key": "F", "type": "tap", "at": [0.5, 0.5], "pointer": 0 }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("保留", StringComparison.Ordinal));
    }

    [Fact]
    public void KeyAction_ParsesAndroidKeyNameAndNumericCode()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "keys",
          "bindings": [
            { "key": "F1", "type": "key", "keycode": "HOME" },
            { "key": "F2", "type": "key", "keycode": 4 },
            { "key": "F3", "type": "key", "keycode": 26 }
          ]
        }
        """);

        Assert.Equal(3, profile.BindingCount);
        Assert.Contains(profile.Bindings, item => item.Action.AndroidKeyCode == 3);
        Assert.Contains(profile.Bindings, item => item.Action.AndroidKeyCode == 4);
        Assert.Contains(profile.Bindings, item => item.Action.AndroidKeyCode == 26);
    }

    [Fact]
    public void SwitchKey_IsCompiledAndWarnedWhenAlsoBound()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "switch",
          "switchKey": "F12",
          "bindings": [
            { "key": "F12", "type": "tap", "at": [0.5, 0.5] }
          ]
        }
        """);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Issues));
        Assert.Equal(KeymapTestKit.Vk("F12"), result.Compiled!.SwitchKey);
        Assert.Contains(result.Issues, issue => issue.Severity == KeymapIssueSeverity.Warning);
    }

    [Fact]
    public void Fps_FlatLookUsesAtAsCentreAndDefaultsToRecenter()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "key": "F9", "type": "fps", "at": [0.3, 0.4], "radius": [0.15, 0.2], "sensitivity": 1.5 }]
        """);

        var binding = Assert.Single(profile.Bindings);
        var look = profile.Look!;
        Assert.Same(binding, profile.LookOwner);
        Assert.Equal(0, profile.LookPointer);
        Assert.Equal(new KeymapPoint(0.3, 0.4), look.Center);
        Assert.Equal(0.15, look.Radius.X, 4);
        Assert.Equal(0.2, look.Radius.Y, 4);
        Assert.Equal(1.5, look.Sensitivity);
        Assert.Equal(MouseLookMode.Recenter, look.Mode);
        // The button cap sits on the same point: at is both position and camera centre.
        Assert.Equal(new KeymapPoint(0.3, 0.4), binding.Action.At);
    }

    [Fact]
    public void Fps_FlatLookModeAndPointerAreCompiled()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "key": "F9", "type": "fps", "at": [0.5, 0.5], "radius": 0.2,
           "lookMode": "clamp", "pointer": 3, "invertY": true }]
        """);

        var look = profile.Look!;
        Assert.Equal(MouseLookMode.Clamp, look.Mode);
        Assert.Equal(3, look.Pointer);
        Assert.Equal(3, profile.LookPointer);
        Assert.True(look.InvertY);
        Assert.Equal(0.2, look.Radius.X, 4);
        Assert.Equal(0.2, look.Radius.Y, 4);
    }

    [Fact]
    public void LookPad_SensitivityAndInvertYAreCompiled()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "key": "X", "type": "lookPad", "at": [0.5, 0.5], "radius": [0.1, 0.1],
           "sensitivity": 1.75, "invertY": true }]
        """);

        var action = Assert.Single(profile.Bindings).Action;
        Assert.Equal(1.75, action.LookSensitivity);
        Assert.True(action.LookInvertY);
        Assert.Null(profile.Look);
    }

    [Fact]
    public void Fps_NestedLookPropertyIsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "nested look",
          "bindings": [
            { "key": "F9", "type": "fps",
              "look": { "center": [0.6, 0.6], "radius": [0.3, 0.3] } }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(
            result.Issues,
            issue => issue.Message.Contains("look", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Fps_UnknownLookModeIsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "bad look",
          "bindings": [
            { "key": "F9", "type": "fps", "at": [0.5, 0.5], "radius": 0.2, "lookMode": "sticky" }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "bindings[0].lookMode");
    }

    [Fact]
    public void Fps_LookRadiusOutsideFrameWarns()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "edge look",
          "bindings": [
            { "key": "F9", "type": "fps", "at": [0.9, 0.5], "radius": [0.3, 0.2] }
          ]
        }
        """);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Issues));
        Assert.Contains(
            result.Issues,
            issue => issue.Severity == KeymapIssueSeverity.Warning &&
                     issue.Path == "bindings[0].radius" &&
                     issue.Message.Contains("超出画面", StringComparison.Ordinal));
    }

    [Fact]
    public void FpsLookAndMouseLook_AreMutuallyExclusive()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "both looks",
          "mouse": { "right": { "type": "mouseLook", "center": [0.45, 0.5], "radius": [0.3, 0.3] } },
          "bindings": [
            { "key": "F9", "type": "fps", "at": [0.5, 0.5], "radius": 0.2 }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(
            result.Issues,
            issue => issue.Path == "look" && issue.Message.Contains("只能配置一个", StringComparison.Ordinal));
    }

    [Fact]
    public void Fps_LookPointerIsReservedFromButtons()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "pointer conflict",
          "bindings": [
            { "key": "F9", "type": "fps", "at": [0.5, 0.5], "radius": 0.2, "pointer": 2 },
            { "key": "F", "type": "tap", "at": [0.5, 0.5], "pointer": 2 }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("保留", StringComparison.Ordinal));
    }

    [Fact]
    public void Fps_FirstButtonOwnsTheSingleCameraRange()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "two fps",
          "bindings": [
            { "key": "F9", "type": "fps", "at": [0.4, 0.4], "radius": [0.15, 0.15] },
            { "key": "F10", "type": "fps", "at": [0.6, 0.6], "radius": [0.3, 0.3] }
          ]
        }
        """);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Issues));
        Assert.Equal(new KeymapPoint(0.4, 0.4), result.Compiled!.Look!.Center);
        Assert.Equal(0.15, result.Compiled.Look!.Radius.X, 4);
        // The second FPS button keeps its own position but cannot change the profile camera.
        Assert.Equal(new KeymapPoint(0.6, 0.6), result.Compiled.Bindings[1].Action.At);
        Assert.Contains(
            result.Issues,
            issue => issue.Severity == KeymapIssueSeverity.Warning &&
                     issue.Path == "bindings[1]" &&
                     issue.Message.Contains("只有一个视角范围", StringComparison.Ordinal));
    }

    [Fact]
    public void MouseLook_DefaultsAndClampsRadius()
    {
        var profile = KeymapTestKit.CompileBindings("[]", """
        { "right": { "type": "mouseLook", "radius": 0.9 } }
        """);

        var look = profile.Mouse.Right!.Look!;
        Assert.Equal(0.45, look.Radius.X);
        Assert.Equal(0.45, look.Radius.Y);
        Assert.Equal(0.5, look.Center.X);
        Assert.Equal(0, look.Pointer);
        Assert.Equal(MouseLookMode.Recenter, look.Mode);
    }

    [Fact]
    public void Joystick_RadiusIsAlwaysCircularAndKeepsBoostKey()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "joy",
          "bindings": [
            { "type": "joystick", "at": [0.5, 0.5], "radius": 0.2,
              "strength": 0.5, "boostKey": "LeftShift",
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" } }
          ]
        }
        """);

        var action = Assert.Single(profile.Bindings).Action;
        Assert.Equal(KeymapActionKind.Joystick, action.Kind);
        Assert.Equal(0.2, action.Radius, 4);
        Assert.Equal(0.2, action.RadiusX, 4);
        Assert.Equal(0.2, action.RadiusY, 4);
        Assert.Equal(0.5, action.Strength, 4);
        Assert.Equal(KeymapTestKit.Vk("LeftShift"), Assert.Single(action.BoostKeys));
    }

    [Fact]
    public void Joystick_StrengthJitterDefaultsOnAndCanBeDisabled()
    {
        var on = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "joy",
          "bindings": [
            { "type": "joystick", "at": [0.5, 0.5], "radius": 0.2,
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" } }
          ]
        }
        """);
        Assert.True(Assert.Single(on.Bindings).Action.StrengthJitter);

        var off = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "joy",
          "bindings": [
            { "type": "joystick", "at": [0.5, 0.5], "radius": 0.2, "strengthJitter": false,
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" } }
          ]
        }
        """);
        Assert.False(Assert.Single(off.Bindings).Action.StrengthJitter);
    }

    [Fact]
    public void Joystick_EllipticalRadiusIsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "joy",
          "bindings": [
            { "type": "joystick", "at": [0.5, 0.5], "radius": [0.2, 0.12],
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" } }
          ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "bindings[0].radius");
    }

    [Fact]
    public void Joystick_BoostClippedByFrameWarns()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "joy",
          "bindings": [
            { "type": "joystick", "at": [0.5, 0.15], "radius": 0.2, "strength": 1.0,
              "boostKey": "LeftShift",
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" } }
          ]
        }
        """);

        // centerY - 2 * radius * strength < 0: the runtime clamps both normal and boosted up
        // movement to y=0, so W+Boost would look identical to W. The compiler must warn.
        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Issues));
        Assert.Contains(
            result.Issues,
            issue => issue.Severity == KeymapIssueSeverity.Warning &&
                     issue.Path.Contains("boostKey") &&
                     issue.Message.Contains("钳制"));
    }

    [Fact]
    public void LookPad_CircleOutsideFrameWarns()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "eye",
          "bindings": [
            { "type": "lookPad", "key": "X", "at": [0.9, 0.5], "radius": [0.3, 0.2] }
          ]
        }
        """);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Issues));
        Assert.Contains(
            result.Issues,
            issue => issue.Severity == KeymapIssueSeverity.Warning &&
                     issue.Path.Contains("radius") &&
                     issue.Message.Contains("Clamp"));
    }

    [Fact]
    public void Joystick_BoostKeyMustBeKeyboardAndNotADirection()
    {
        var mouse = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "joy",
          "bindings": [
            { "type": "joystick", "at": [0.5, 0.5], "boostKey": "MouseLeft",
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" } }
          ]
        }
        """);
        Assert.False(mouse.IsValid);
        Assert.Contains(mouse.Issues, issue => issue.Path.Contains("boostKey"));

        var direction = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "joy",
          "bindings": [
            { "type": "joystick", "at": [0.5, 0.5], "boostKey": "W",
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" } }
          ]
        }
        """);
        Assert.False(direction.IsValid);
        Assert.Contains(direction.Issues, issue => issue.Path.Contains("boostKey"));
    }

    [Fact]
    public void TapRepeat_OverridesHold()
    {
        var profile = KeymapTestKit.CompileBindings("""
        [{ "key": "R", "type": "tap", "at": [0.5, 0.5], "duration": 40,
           "repeat": true, "hold": true, "interval": 80 }]
        """);

        var action = Assert.Single(profile.Bindings).Action;
        Assert.True(action.Repeat);
        Assert.False(action.Hold);
    }

    [Theory]
    [InlineData("steer")]
    [InlineData("latch")]
    [InlineData("pinch")]
    [InlineData("multiSwipe")]
    [InlineData("toggle")]
    [InlineData("layer")]
    [InlineData("touch")]
    [InlineData("hold")]
    [InlineData("pressSwipe")]
    [InlineData("rapidTap")]
    public void UnknownActionTypes_AreRejected(string type)
    {
        var result = KeymapTestKit.Load($$"""
        {
          "version": 1,
          "name": "unknown",
          "bindings": [ { "key": "Q", "type": "{{type}}", "at": [0.5, 0.5] } ]
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue =>
            issue.Severity == KeymapIssueSeverity.Error &&
            issue.Message.Contains("未知的动作类型", StringComparison.Ordinal));
    }

    [Fact]
    public void UnknownMouseButton_IsRejected()
    {
        var result = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "mouse",
          "mouse": { "back": { "type": "tap", "at": [0.5, 0.5] } },
          "bindings": []
        }
        """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "mouse.back");
    }
}
