using Joruvo.Keymap;

namespace Joruvo.Keymap.Tests;

public sealed class KeymapOverlayTests
{
    private const string Sample = """
        {
          "version": 1,
          "name": "overlay sample",
          "bindings": [
            { "id": "move", "name": "移动", "type": "joystick", "at": [0.13, 0.78],
              "radius": 0.1,
              "directions": { "up": "KeyW", "down": "KeyS", "left": "KeyA", "right": "KeyD" } },
            { "name": "开火", "type": "fire", "key": "MouseLeft", "at": [0.88, 0.72],
              "box": [0.08, 0.05] },
            { "name": "视角", "type": "fps", "key": "F8", "at": [0.5, 0.5],
              "radius": [0.2, 0.26] },
            { "name": "拖拽", "type": "swipe", "key": "F9",
              "from": [0.2, 0.8], "to": [0.8, 0.2], "duration": 200 }
          ]
        }
        """;

    [Fact]
    public void Build_returns_look_joystick_button_and_swipe_markers()
    {
        var loaded = KeymapLoader.LoadJson(Sample);
        Assert.True(loaded.IsValid, string.Join('\n', loaded.Issues));

        var items = KeymapOverlayBuilder.Build(loaded.Compiled!);

        var look = Assert.Single(items, item => item.Kind == KeymapOverlayKind.Look);
        Assert.Equal(0.5, look.At.X, 4);
        Assert.Equal(0.26, look.RadiusY, 4);
        Assert.Equal("F8", look.KeyCaption);

        var joystick = Assert.Single(items, item => item.Kind == KeymapOverlayKind.Joystick);
        Assert.Equal("移动", joystick.Label);
        Assert.Equal("WASD", joystick.Caption);
        Assert.Equal(0.13, joystick.At.X, 4);
        Assert.Equal(0.1, joystick.Radius, 4);
        Assert.Equal(0.1, joystick.RadiusX, 4);
        Assert.Equal(0.1, joystick.RadiusY, 4);
        Assert.True(joystick.HasCircle);
        Assert.Contains("MouseLeft", items.Single(item => item.Label == "开火").Detail);
        var fire = items.Single(item => item.Label == "开火");
        Assert.Equal("M1", fire.Caption);
        Assert.Equal("M1", fire.KeyCaption);
        Assert.Equal(0.08, fire.Width, 4);
        Assert.Equal(0.05, fire.Height, 4);
        Assert.True(fire.HasBox);

        var swipe = Assert.Single(items, item => item.Kind == KeymapOverlayKind.Swipe);
        Assert.Equal("F9", swipe.Caption);
        Assert.Equal(0.2, swipe.At.X, 4);
        Assert.NotNull(swipe.To);
        Assert.Equal(0.8, swipe.To!.Value.X, 4);
    }

    [Fact]
    public void Build_skips_the_look_range_for_the_live_projection()
    {
        var loaded = KeymapLoader.LoadJson(Sample);
        Assert.True(loaded.IsValid, string.Join('\n', loaded.Issues));

        var items = KeymapOverlayBuilder.Build(loaded.Compiled!, includeLook: false);

        Assert.DoesNotContain(items, item => item.Kind == KeymapOverlayKind.Look);
        Assert.Contains(items, item => item.Label == "开火");
    }

    [Fact]
    public void Build_keeps_the_fps_cap_on_at_without_the_live_range()
    {
        var loaded = KeymapLoader.LoadJson("""
            {
              "version": 1,
              "name": "fps cursor",
              "bindings": [
                { "name": "FPS", "type": "fps", "key": "F8", "cursorAt": [0.3, 0.4],
                  "at": [0.55, 0.6], "radius": [0.2, 0.26] }
              ]
            }
            """);
        Assert.True(loaded.IsValid, string.Join('\n', loaded.Issues));

        // The live projection draws the FPS button cap on `at` (the camera centre); the camera
        // range circle is an editing aid, so there is no separate look marker to duplicate.
        var live = KeymapOverlayBuilder.Build(loaded.Compiled!, includeLook: true, includeLookRange: false);
        Assert.DoesNotContain(live, item => item.Kind == KeymapOverlayKind.Look);
        var cap = Assert.Single(live, item => item.Kind == KeymapOverlayKind.Button);
        Assert.Equal(0.55, cap.At.X, 4);
        Assert.Equal(0.6, cap.At.Y, 4);
        Assert.Equal("F8", cap.KeyCaption);

        var editor = KeymapOverlayBuilder.Build(loaded.Compiled!);
        var range = Assert.Single(editor, item => item.Kind == KeymapOverlayKind.Look);
        Assert.Equal(0.55, range.At.X, 4);
        Assert.Equal(0.6, range.At.Y, 4);
        Assert.Equal(0.26, range.RadiusY, 4);
    }

    [Fact]
    public void Build_uses_the_first_macro_step_for_a_multi_tap_marker()
    {
        var loaded = KeymapLoader.LoadJson("""
            {
              "version": 1,
              "name": "macro",
              "bindings": [
                { "name": "三连击", "type": "multiTap", "key": "KeyR", "at": [0.72, 0.88],
                  "count": 3, "interval": 60, "duration": 40, "box": [0.07, 0.055] }
              ]
            }
            """);
        Assert.True(loaded.IsValid, string.Join('\n', loaded.Issues));

        var item = Assert.Single(KeymapOverlayBuilder.Build(loaded.Compiled!));
        Assert.Equal("三连击", item.Label);
        Assert.Equal("R", item.Caption);
        Assert.Equal(0.72, item.At.X, 4);
        Assert.Equal(0.88, item.At.Y, 4);
        Assert.True(item.HasBox);
    }

    [Fact]
    public void Build_skips_hidden_buttons_and_a_hidden_fps_range()
    {
        var loaded = KeymapLoader.LoadJson("""
            {
              "version": 1,
              "name": "hidden",
              "bindings": [
                { "name": "FPS", "type": "fps", "key": "F8", "at": [0.5, 0.5],
                  "radius": [0.2, 0.26], "hidden": true },
                { "name": "开火", "type": "fire", "key": "MouseLeft", "at": [0.88, 0.72],
                  "hidden": true },
                { "name": "背包", "type": "tapToggle", "key": "Tab", "at": [0.95, 0.1] }
              ]
            }
            """);
        Assert.True(loaded.IsValid, string.Join('\n', loaded.Issues));
        Assert.Equal(3, loaded.Compiled!.BindingCount);
        Assert.True(loaded.Compiled.Bindings[0].Hidden);

        // The live projection and the editor overlay both skip hidden markers. A hidden FPS button
        // also suppresses its camera-range marker (otherwise the range would still cover the
        // crosshair in the editor-style projection).
        var live = KeymapOverlayBuilder.Build(loaded.Compiled, includeLook: true, includeLookRange: false);
        var editor = KeymapOverlayBuilder.Build(loaded.Compiled);
        Assert.DoesNotContain(live, item => item.Kind == KeymapOverlayKind.Look);
        Assert.DoesNotContain(editor, item => item.Kind == KeymapOverlayKind.Look);
        Assert.DoesNotContain(live, item => item.Label is "FPS" or "开火");
        Assert.Single(live);
        Assert.Equal("背包", live[0].Label);
    }

    [Fact]
    public void Build_skips_actions_without_a_touch_point()
    {
        var loaded = KeymapLoader.LoadJson("""
            {
              "version": 1,
              "name": "key only",
              "bindings": [ { "name": "主页", "type": "key", "key": "F7", "keycode": "HOME" } ]
            }
            """);
        Assert.True(loaded.IsValid, string.Join('\n', loaded.Issues));

        Assert.Empty(KeymapOverlayBuilder.Build(loaded.Compiled!));
    }
}
