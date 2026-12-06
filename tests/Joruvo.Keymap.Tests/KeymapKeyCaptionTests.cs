using Joruvo.Keymap;

namespace Joruvo.Keymap.Tests;

public sealed class KeymapKeyCaptionTests
{
    [Theory]
    [InlineData("KeyC", "C")]
    [InlineData("C", "C")]
    [InlineData("KeyW", "W")]
    [InlineData("MouseLeft", "M1")]
    [InlineData("MouseRight", "M2")]
    [InlineData("MouseMiddle", "M3")]
    [InlineData("MouseX1", "M4")]
    [InlineData("MouseX2", "M5")]
    [InlineData("Space", "Space")]
    [InlineData("F8", "F8")]
    [InlineData("LeftShift", "LShift")]
    [InlineData("VK:0x43", "C")]
    public void Trigger_is_displayed_as_a_compact_key_cap(string trigger, string expected)
    {
        Assert.Equal(expected, KeymapKeyCaption.ForTrigger(trigger));
    }

    [Fact]
    public void Virtual_keys_cover_letters_digits_function_and_navigation_keys()
    {
        Assert.Equal("C", KeymapKeyCaption.ForVirtualKey(0x43));
        Assert.Equal("4", KeymapKeyCaption.ForVirtualKey(0x34));
        Assert.Equal("F12", KeymapKeyCaption.ForVirtualKey(0x7B));
        Assert.Equal("←", KeymapKeyCaption.ForVirtualKey(0x25));
        Assert.Equal("N7", KeymapKeyCaption.ForVirtualKey(0x67));
    }

    [Fact]
    public void Binding_uses_the_trigger_and_joystick_direction_order()
    {
        Assert.Equal("C", KeymapKeyCaption.ForBinding(new KeymapBinding { Key = "KeyC" }));
        Assert.Equal("M1", KeymapKeyCaption.ForBinding(new KeymapBinding { Key = "MouseLeft" }));
        Assert.Equal("A/B", KeymapKeyCaption.ForBinding(new KeymapBinding { Keys = ["A", "B"] }));

        var joystick = new KeymapBinding
        {
            Type = "joystick",
            Directions = new Dictionary<string, string>
            {
                ["up"] = "KeyW",
                ["down"] = "KeyS",
                ["left"] = "KeyA",
                ["right"] = "KeyD",
            },
        };
        Assert.Equal("WASD", KeymapKeyCaption.ForBinding(joystick));
    }

    [Fact]
    public void Compiled_binding_caption_comes_from_the_resolved_trigger()
    {
        var loaded = KeymapLoader.LoadJson("""
            {
              "version": 1,
              "name": "caption",
              "bindings": [
                { "name": "移动", "type": "joystick", "at": [0.13, 0.78],
                  "radius": 0.1,
                  "directions": { "up": "KeyW", "down": "KeyS", "left": "KeyA", "right": "KeyD" } },
                { "name": "开火", "type": "fire", "key": "MouseLeft", "at": [0.88, 0.72] },
                { "name": "蹲", "type": "tap", "key": "KeyC", "at": [0.7, 0.8], "hold": true }
              ]
            }
            """);
        Assert.True(loaded.IsValid, string.Join('\n', loaded.Issues));

        var bindings = loaded.Compiled!.Bindings;
        Assert.Equal("WASD", KeymapKeyCaption.ForCompiledBinding(bindings[0]));
        Assert.Equal("M1", KeymapKeyCaption.ForCompiledBinding(bindings[1]));
        Assert.Equal("C", KeymapKeyCaption.ForCompiledBinding(bindings[2]));
    }
}
