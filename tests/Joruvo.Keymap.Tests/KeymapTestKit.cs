using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Keymap.Tests;

internal sealed class TestClock
{
    public long Now { get; set; } = 1_000;

    public long Read() => Now;

    public void Advance(long milliseconds) => Now += milliseconds;
}

internal sealed class RecordingInputSink : IInputSink
{
    public List<string> Events { get; } = [];

    public List<(ulong Sequence, bool Paste, string Text)> Clipboards { get; } = [];

    public void Touch(
        MotionAction action,
        long pointerId,
        int x,
        int y,
        int frameWidth,
        int frameHeight,
        MotionButton buttons,
        MotionButton actionButton,
        bool droppable)
    {
        Events.Add($"touch {action} {pointerId} {x},{y} {frameWidth}x{frameHeight} drop={droppable}");
    }

    public void Key(KeyEventAction action, int androidKeyCode, uint repeat, MetaState metaState)
    {
        Events.Add($"key {action} {androidKeyCode} repeat={repeat} meta={(uint)metaState}");
    }

    public void Scroll(int x, int y, int frameWidth, int frameHeight, float horizontal, float vertical)
    {
        Events.Add($"scroll {x},{y} {frameWidth}x{frameHeight} h={horizontal} v={vertical}");
    }

    public void Back(KeyEventAction action)
    {
        Events.Add($"back {action}");
    }

    public void GetClipboard(CopyKey copyKey)
    {
        Events.Add($"get-clipboard {copyKey}");
    }

    public void Command(ControlMessageType command)
    {
        Events.Add($"command {command}");
    }

    public void SetDisplayPower(bool on)
    {
        Events.Add($"display-power {on}");
    }

    public void SetClipboard(ulong sequence, bool paste, string text)
    {
        Clipboards.Add((sequence, paste, text));
        Events.Add($"clipboard {sequence} paste={paste} \"{text}\"");
    }

    public string[] Touches(string action) =>
        [.. Events.Where(e => e.StartsWith($"touch {action} ", StringComparison.Ordinal))];
}

internal static class KeymapTestKit
{
    public static KeymapFileResult Load(string json) => KeymapLoader.LoadJson(json);

    public static CompiledProfile Compile(string json)
    {
        var result = Load(json);
        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Issues));
        return result.Compiled!;
    }

    public static CompiledProfile CompileBindings(string bindings, string mouse = "{}", string extra = "")
    {
        var json = $$"""
        {
          "version": 1,
          "name": "测试",
          "canvas": { "mode": "normalized" },
          "randomOffset": false,
          "mouse": {{mouse}},
          "bindings": {{bindings}}
          {{extra}}
        }
        """;
        return Compile(json);
    }

    public static int Vk(string name)
    {
        Assert.True(KeymapNames.TryParse(name, out var vk), "unknown key " + name);
        return vk;
    }

    public static int? AndroidKey(string name)
    {
        return AndroidKeyCode.TryParse(name, out var code) ? code : null;
    }
}

/// <summary>The profile template from the design document, also used by the shipped PUBG sample.</summary>
internal static class KeymapSamples
{
    public const string Pubg = """
    {
      "version": 1,
      "name": "和平精英（模板）",
      "match": { "package": "com.tencent.tmgp.pubgmhd" },
      "priority": 10,
      "canvas": { "mode": "normalized", "orientation": "landscape" },
      "switchKey": "F12",
      "description": "坐标基于 16:9 默认 HUD，仅作起点。",
      "mouse": {
        "right": {
          "type": "mouseLook",
          "sensitivity": 1.0,
          "invertY": false,
          "pointer": 0,
          "center": [0.50, 0.50],
          "radius": [0.20, 0.26],
          "mode": "Recenter"
        },
        "left": {
          "type": "tap",
          "at": [0.88, 0.72],
          "duration": 40,
          "hold": true
        }
      },
      "bindings": [
        { "key": "W", "type": "swipe", "from": [0.12, 0.78], "to": [0.12, 0.66], "duration": 100, "hold": true },
        { "key": "Space", "type": "tap", "at": [0.91, 0.82], "duration": 50 },
        { "key": "R", "type": "tap", "at": [0.72, 0.88], "duration": 40, "repeat": true, "interval": 80 },
        { "type": "joystick", "at": [0.12, 0.82], "radius": 0.10, "strength": 1.0,
          "directions": { "up": "ArrowUp", "down": "ArrowDown", "left": "ArrowLeft", "right": "ArrowRight" } },
        {
          "key": "1",
          "type": "macro",
          "steps": [
            { "type": "tap", "at": [0.08, 0.12], "duration": 50 },
            { "wait": 120 },
            { "type": "tap", "at": [0.08, 0.24], "duration": 50 }
          ]
        }
      ]
    }
    """;
}
