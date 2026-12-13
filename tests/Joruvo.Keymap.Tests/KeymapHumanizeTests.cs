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
    public void Humanize_RepeatTapVariesDurationAndLiftPoint()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "tap humanize",
          "randomOffset": true,
          "randomOffsetPixels": 12,
          "bindings": [
            { "key": "Space", "type": "tap", "at": [0.5, 0.5], "duration": 50,
              "repeat": true, "interval": 400 }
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

        Assert.True(durations.Distinct().Count() > 1, "repeat tap duration should vary");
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

        var space = KeymapTestKit.Vk("Space");
        runtime.KeyDown(space, KeymapModifiers.None);
        clock.Advance(50);
        runtime.Tick();
        Assert.Empty(sink.Touches("Up"));

        runtime.KeyUp(space, KeymapModifiers.None);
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

    [Fact]
    public void Humanize_JoystickWithoutSmoothingStillRamps()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "joystick auto smoothing",
          "randomOffset": true,
          "randomOffsetPixels": 4,
          "bindings": [
            {
              "type": "joystick", "at": [0.5, 0.5], "radius": 0.2,
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
            }
          ]
        }
        """);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        var down = ParsePoint(Assert.Single(sink.Touches("Down")));
        clock.Advance(4);
        runtime.Tick();

        // No `smoothing` field: humanization must derive the settle time instead of snapping the
        // finger from the centre to the rim in one packet.
        var first = ParsePoint(sink.Touches("Move")[^1]);
        Assert.InRange(Math.Abs(first.Y - down.Y), 0, 4);

        for (var i = 0; i < 80; i++)
        {
            clock.Advance(4);
            runtime.Tick();
        }

        // radius 0.2 * short side 199 = 40 px; the press radial gain may shorten it a little.
        var settled = ParsePoint(sink.Touches("Move")[^1]);
        Assert.InRange(down.Y - settled.Y, 32, 48);
    }

    [Fact]
    public void Humanize_JoystickKeepsMomentumWhenTheDirectionChanges()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "joystick momentum",
          "randomOffset": true,
          "randomOffsetPixels": 8,
          "bindings": [
            {
              "type": "joystick", "at": [0.5, 0.5], "radius": 0.3,
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
            }
          ]
        }
        """);

        var w = KeymapTestKit.Vk("W");
        var d = KeymapTestKit.Vk("D");
        runtime.KeyDown(w, KeymapModifiers.None);
        Advance(clock, runtime, 6);

        var before0 = LastMovePoint(sink);
        Advance(clock, runtime, 3);
        var before1 = LastMovePoint(sink);
        var beforeSpeed = Distance(before0, before1);
        Assert.True(beforeSpeed >= 4, $"the press should still be travelling, moved {beforeSpeed:0.0} px");

        // W -> W+D changes the target while the finger is still moving. A fresh interpolation would
        // restart from rest (zero velocity) at the seam; the spring keeps its momentum.
        runtime.KeyDown(d, KeymapModifiers.None);
        Advance(clock, runtime, 3);
        var after = LastMovePoint(sink);
        var afterSpeed = Distance(before1, after);
        Assert.True(
            afterSpeed >= beforeSpeed * 0.3,
            $"direction change stalled: {afterSpeed:0.0} px after the change vs {beforeSpeed:0.0} px before");
    }

    [Fact]
    public void Humanize_JoystickKeepsReportingWhileHeldStill()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "joystick hold",
          "randomOffset": true,
          "randomOffsetPixels": 4,
          "bindings": [
            {
              "type": "joystick", "at": [0.5, 0.5], "radius": 0.2,
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
            }
          ]
        }
        """);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        Advance(clock, runtime, 100);
        var start = sink.Touches("Move").Length;
        Advance(clock, runtime, 60);

        var held = sink.Touches("Move").Skip(start).Select(ParsePoint).ToList();
        Assert.True(held.Count >= 20, $"a held stick should keep reporting, got {held.Count} samples");
        Assert.True(
            held.Distinct().Count() >= 5,
            "a held stick must not freeze on one pixel");
        var spread = held.Max(point => point.Y) - held.Min(point => point.Y);
        Assert.InRange(spread, 1, 14);
    }

    [Fact]
    public void Humanize_JoystickBoostStaysInsideTheStick()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "joystick boost",
          "randomOffset": true,
          "randomOffsetPixels": 8,
          "bindings": [
            {
              "type": "joystick", "at": [0.5, 0.5], "radius": 0.2, "boostKey": "LeftShift",
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
            }
          ]
        }
        """);

        runtime.KeyDown(KeymapTestKit.Vk("LeftShift"), KeymapModifiers.Shift);
        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.Shift);
        var down = ParsePoint(Assert.Single(sink.Touches("Down")));
        Advance(clock, runtime, 100);

        // Boost reaches exactly two radii; the contact noise must not push it past the disc.
        var settled = LastMovePoint(sink);
        var distance = Distance(down, settled);
        Assert.InRange(distance, 66, 90);
    }

    [Fact]
    public void Humanize_JoystickDiagonalIsNotExactlyFortyFiveDegrees()
    {
        var (runtime, sink, clock) = Create("""
        {
          "version": 1,
          "name": "joystick diagonal",
          "randomOffset": true,
          "randomOffsetPixels": 32,
          "bindings": [
            {
              "type": "joystick", "at": [0.5, 0.5], "radius": 0.3,
              "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
            }
          ]
        }
        """);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        runtime.KeyDown(KeymapTestKit.Vk("D"), KeymapModifiers.None);
        var down = ParsePoint(Assert.Single(sink.Touches("Down")));
        Advance(clock, runtime, 100);

        var settled = LastMovePoint(sink);
        var degrees = Math.Abs(Math.Atan2(settled.Y - down.Y, settled.X - down.X)) * 180 / Math.PI;
        Assert.True(
            Math.Abs(degrees - 45) > 0.2,
            $"a two-key diagonal must not be an exact 45 degrees (got {degrees:0.00})");
    }

    [Fact]
    public void Humanize_StrengthJitterShortensTheReach()
    {
        static (int X, int Y) Run(bool strengthJitter)
        {
            var json = $$"""
            {
              "version": 1,
              "name": "joystick reach",
              "randomOffset": true,
              "randomOffsetPixels": 32,
              "bindings": [
                {
                  "type": "joystick", "at": [0.5, 0.5], "radius": 0.4,
                  "strengthJitter": {{(strengthJitter ? "true" : "false")}},
                  "directions": { "up": "W", "down": "S", "left": "A", "right": "D" }
                }
              ]
            }
            """;
            var profile = KeymapTestKit.Compile(json);
            var sink = new RecordingInputSink();
            var clock = new TestClock();
            var runtime = new KeymapRuntime(sink, clock: clock.Read, random: new Random(777));
            runtime.SetProfile(profile);
            runtime.SetFrameSize(1000, 500);
            runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
            Advance(clock, runtime, 150);
            return LastMovePoint(sink);
        }

        // Same seed and identical noise phases, so the only difference is the press radial gain.
        var exact = Run(strengthJitter: false);
        var shortened = Run(strengthJitter: true);
        Assert.True(
            shortened.Y > exact.Y,
            $"radial jitter should stop short of the same radius (exact y={exact.Y}, jittered y={shortened.Y})");
    }

    private static void Advance(TestClock clock, KeymapRuntime runtime, int ticks)
    {
        for (var i = 0; i < ticks; i++)
        {
            clock.Advance(4);
            runtime.Tick();
        }
    }

    private static (int X, int Y) LastMovePoint(RecordingInputSink sink) =>
        ParsePoint(sink.Touches("Move")[^1]);

    private static double Distance((int X, int Y) a, (int X, int Y) b) =>
        Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));

    private static (int X, int Y) ParsePoint(string touchEvent)
    {
        var coordinates = touchEvent.Split(' ')[3].Split(',');
        return (
            int.Parse(coordinates[0], CultureInfo.InvariantCulture),
            int.Parse(coordinates[1], CultureInfo.InvariantCulture));
    }
}
