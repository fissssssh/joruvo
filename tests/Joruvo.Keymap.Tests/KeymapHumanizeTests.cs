using System.Globalization;
using Joruvo.Input;

namespace Joruvo.Keymap.Tests;

/// <summary>
/// M6.7 human-like input: clicks, joysticks and swipes should not replay the exact same path on
/// every press. All variation is opt-out through the existing <c>randomOffset</c> switch.
/// </summary>
public sealed class KeymapHumanizeTests
{
    private static (KeymapRuntime Runtime, RecordingInputSink Sink, TestClock Clock) Create(string json)
    {
        var profile = KeymapTestKit.Compile(json);
        var sink = new RecordingInputSink();
        var clock = new TestClock();
        var runtime = new KeymapRuntime(sink, clock: clock.Read, random: new Random(12345));
        runtime.SetProfile(profile);
        runtime.SetFrameSize(200, 200);
        return (runtime, sink, clock);
    }

    [Fact]
    public void Humanize_TapVariesDurationAndLiftPoint()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "tap humanize",
          "randomOffset": true,
          "randomOffsetPixels": 12,
          "bindings": [
            { "key": "Space", "type": "tap", "at": [0.5, 0.5], "duration": 50 }
          ]
        }
        """);

        var durations = new List<int>();
        var downs = new List<(int X, int Y)>();
        var ups = new List<(int X, int Y)>();
        var space = KeymapTestKit.Vk("Space");
        for (var i = 0; i < 6; i++)
        {
            runtime.KeyDown(space, KeymapModifiers.None);
            downs.Add(ParsePoint(sink.Touches("Down")[^1]));
            var start = clock.Now;
            var upCount = sink.Touches("Up").Length;
            while (sink.Touches("Up").Length == upCount && clock.Now - start < 200)
            {
                clock.Advance(1);
                runtime.Tick();
            }

            durations.Add((int)(clock.Now - start));
            ups.Add(ParsePoint(sink.Touches("Up")[^1]));
            runtime.KeyUp(space, KeymapModifiers.None);
        }

        Assert.True(durations.Distinct().Count() > 1, "tap duration should vary");
        Assert.All(durations, duration => Assert.InRange(duration, 40, 60));
        Assert.Contains(
            Enumerable.Range(0, 6),
            index => downs[index] != ups[index]);
    }

    [Fact]
    public void Humanize_DisabledKeepsExactClick()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "tap exact",
          "randomOffset": false,
          "bindings": [
            { "key": "Space", "type": "tap", "at": [0.5, 0.5], "duration": 50 }
          ]
        }
        """);

        runtime.KeyDown(KeymapTestKit.Vk("Space"), KeymapModifiers.None);
        clock.Advance(49);
        runtime.Tick();
        Assert.Empty(sink.Touches("Up"));

        clock.Advance(1);
        runtime.Tick();
        Assert.Equal((100, 100), ParsePoint(sink.Touches("Down")[0]));
        Assert.Equal((100, 100), ParsePoint(sink.Touches("Up")[0]));
    }

    [Fact]
    public void Humanize_SwipeBendsTheStraightPath()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "swipe humanize",
          "randomOffset": true,
          "randomOffsetPixels": 12,
          "bindings": [
            { "key": "F", "type": "swipe", "from": [0.2, 0.5], "to": [0.8, 0.5], "duration": 100, "steps": 4 }
          ]
        }
        """);

        runtime.KeyDown(KeymapTestKit.Vk("F"), KeymapModifiers.None);
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(10);
            runtime.Tick();
        }

        var moves = sink.Touches("Move").Select(ParsePoint).ToList();
        Assert.True(moves.Count >= 4);
        var start = ParsePoint(sink.Touches("Down")[0]);
        var end = moves[^1];
        var curved = false;
        for (var i = 0; i < moves.Count - 1; i++)
        {
            var t = (double)(i + 1) / moves.Count;
            var expectedY = start.Y + (end.Y - start.Y) * t;
            curved |= Math.Abs(moves[i].Y - expectedY) >= 1;
        }

        Assert.True(curved, "swipe path should not be a perfectly straight line");
    }

    [Fact]
    public void Humanize_JoystickBendsAndVariesTheTarget()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "joystick humanize",
          "randomOffset": true,
          "randomOffsetPixels": 12,
          "bindings": [
            {
              "type": "joystick", "at": [0.5, 0.5], "radius": 0.3, "strength": 1.0,
              "smoothing": 100,
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
            }
          ]
        }
        """);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        for (var i = 0; i < 20; i++)
        {
            clock.Advance(10);
            runtime.Tick();
        }

        var start = ParsePoint(sink.Touches("Down")[0]);
        var moves = sink.Touches("Move").Select(ParsePoint).ToList();
        Assert.True(moves.Count >= 3);
        var end = moves[^1];
        var straightDx = end.X - start.X;
        var straightDy = end.Y - start.Y;
        var length = Math.Sqrt(straightDx * straightDx + straightDy * straightDy);
        Assert.True(length > 10);

        var maxDeviation = moves
            .Take(moves.Count - 1)
            .Max(move =>
            {
                var dx = move.X - start.X;
                var dy = move.Y - start.Y;
                return Math.Abs(straightDx * dy - straightDy * dx) / length;
            });
        Assert.True(maxDeviation >= 1, "joystick path should bow away from the straight line");
        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.None);
    }

    private static (int X, int Y) ParsePoint(string touchEvent)
    {
        var coordinates = touchEvent.Split(' ')[3].Split(',');
        return (
            int.Parse(coordinates[0], CultureInfo.InvariantCulture),
            int.Parse(coordinates[1], CultureInfo.InvariantCulture));
    }
}
