using Joruvo.Keymap;

namespace Joruvo.Keymap.Tests;

public sealed class KeymapWriterTests
{
    private const string Sample = """
        {
          "version": 1,
          "name": "writer sample",
          "canvas": { "mode": "normalized" },
          "switchKey": "F12",
          "bindings": [
            { "id": "fire", "name": "开火", "key": "F8", "type": "tap", "at": [0.8, 0.7], "duration": 60,
              "box": [0.08, 0.05] },
            { "id": "move", "type": "joystick", "at": [0.15, 0.8], "radius": 0.1,
              "strength": 0.5, "boostKey": "LeftShift", "strengthJitter": false,
              "directions": { "up": "KeyW", "down": "KeyS", "left": "KeyA", "right": "KeyD" } }
          ]
        }
        """;

    [Fact]
    public void Serialize_round_trips_and_writes_camel_case()
    {
        var parsed = KeymapLoader.LoadJson(Sample);
        Assert.True(parsed.IsValid, string.Join('\n', parsed.Issues));

        var json = KeymapWriter.Serialize(parsed.Profile!);
        Assert.Contains("\"name\": \"writer sample\"", json);
        Assert.Contains("\"switchKey\": \"F12\"", json);
        Assert.Contains("\"box\"", json);
        Assert.Contains("\"boostKey\": \"LeftShift\"", json);
        Assert.Contains("\"strength\": 0.5", json);
        Assert.Contains("\"strengthJitter\": false", json);
        Assert.DoesNotContain("\"Name\"", json);
        Assert.DoesNotContain("\"Version\"", json);

        var reloaded = KeymapLoader.LoadJson(json);
        Assert.True(reloaded.IsValid, string.Join('\n', reloaded.Issues));
        Assert.Equal(2, reloaded.Profile!.Bindings!.Count);
        Assert.Equal("joystick", reloaded.Profile.Bindings[1].Type);
        Assert.Equal(0.15, reloaded.Profile.Bindings[1].At![0], 4);
        Assert.Equal(0.5, reloaded.Profile.Bindings[1].Strength!.Value, 4);
        Assert.Equal("LeftShift", reloaded.Profile.Bindings[1].BoostKey);
        Assert.False(reloaded.Profile.Bindings[1].StrengthJitter);
        Assert.Equal(0.08, reloaded.Profile.Bindings[0].Box![0], 4);
        Assert.Equal(0.05, reloaded.Profile.Bindings[0].Box![1], 4);
    }

    [Fact]
    public void Serialize_round_trips_the_flat_fps_camera()
    {
        var parsed = KeymapLoader.LoadJson("""
            {
              "version": 1,
              "name": "fps writer",
              "bindings": [
                { "key": "F8", "type": "fps", "mode": "toggle",
                  "at": [0.4, 0.5], "radius": [0.18, 0.22],
                  "lookMode": "clamp", "sensitivity": 1.5, "invertY": true, "pointer": 2,
                  "cursorAt": [0.4, 0.5] }
              ]
            }
            """);
        Assert.True(parsed.IsValid, string.Join('\n', parsed.Issues));

        var json = KeymapWriter.Serialize(parsed.Profile!);
        Assert.Contains("\"lookMode\": \"clamp\"", json);
        Assert.Contains("\"invertY\": true", json);
        Assert.Contains("\"radius\"", json);
        Assert.DoesNotContain("\"look\"", json);

        var reloaded = KeymapLoader.LoadJson(json);
        Assert.True(reloaded.IsValid, string.Join('\n', reloaded.Issues));
        var binding = Assert.Single(reloaded.Profile!.Bindings!);
        Assert.Equal("fps", binding.Type);
        Assert.Equal(0.18, binding.Radius![0], 4);
        Assert.Equal(0.22, binding.Radius[1], 4);
        Assert.Equal("clamp", binding.LookMode);
        Assert.Equal(1.5, binding.Sensitivity!.Value, 4);
        Assert.True(binding.InvertY);
        Assert.Equal(2, binding.Pointer);
    }

    [Fact]
    public void Serialize_round_trips_the_hidden_flag()
    {
        var parsed = KeymapLoader.LoadJson("""
            {
              "version": 1,
              "name": "hidden writer",
              "bindings": [
                { "key": "F8", "type": "fps", "at": [0.5, 0.5], "hidden": true },
                { "key": "F9", "type": "tap", "at": [0.4, 0.4], "hidden": false },
                { "key": "F10", "type": "tap", "at": [0.6, 0.6] }
              ]
            }
            """);
        Assert.True(parsed.IsValid, string.Join('\n', parsed.Issues));

        var json = KeymapWriter.Serialize(parsed.Profile!);
        Assert.Contains("\"hidden\": true", json);

        var reloaded = KeymapLoader.LoadJson(json);
        Assert.True(reloaded.IsValid, string.Join('\n', reloaded.Issues));
        var bindings = reloaded.Profile!.Bindings!;
        Assert.True(bindings[0].Hidden == true);
        Assert.False(bindings[1].Hidden == true);
        Assert.Null(bindings[2].Hidden);
        Assert.True(reloaded.Compiled!.Bindings[0].Hidden);
        Assert.False(reloaded.Compiled.Bindings[1].Hidden);
    }

    [Fact]
    public void SaveFile_writes_and_reloads_an_atomic_file()
    {
        var parsed = KeymapLoader.LoadJson(Sample);
        Assert.True(parsed.IsValid);
        var path = Path.Combine(Path.GetTempPath(), "joruvo-writer-" + Guid.NewGuid().ToString("N") + ".json");

        try
        {
            var saved = KeymapWriter.SaveFile(parsed.Profile!, path);
            Assert.True(saved.Success, string.Join('\n', saved.Issues));
            Assert.True(File.Exists(path));
            Assert.Empty(Directory.GetFiles(
                Path.GetDirectoryName(path)!,
                Path.GetFileName(path) + ".tmp-*"));

            var reloaded = KeymapLoader.LoadFile(path);
            Assert.True(reloaded.IsValid);
            Assert.Equal("writer sample", reloaded.Compiled!.Name);
            Assert.Equal(2, reloaded.Compiled.BindingCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SaveFile_rejects_invalid_profiles_without_writing()
    {
        var parsed = KeymapLoader.LoadJson("""
            { "version": 1, "name": "bad", "bindings": [ { "type": "tap", "key": "F8" } ] }
            """);
        var path = Path.Combine(Path.GetTempPath(), "joruvo-writer-bad-" + Guid.NewGuid().ToString("N") + ".json");

        var saved = KeymapWriter.SaveFile(parsed.Profile!, path);

        Assert.False(saved.Success);
        Assert.Contains(saved.Issues, issue => issue.Severity == KeymapIssueSeverity.Error);
        Assert.False(File.Exists(path));
    }
}
