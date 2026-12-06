using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Keymap.Tests;

public sealed class KeymapRuntimeTests
{
    private static (KeymapRuntime Runtime, RecordingInputSink Sink, TestClock Clock) Create(
        string bindings,
        string mouse = "{}",
        int width = 1000,
        int height = 500)
    {
        var profile = KeymapTestKit.CompileBindings(bindings, mouse);
        var sink = new RecordingInputSink();
        var clock = new TestClock();
        var runtime = new KeymapRuntime(sink, clock: clock.Read);
        runtime.SetProfile(profile);
        runtime.SetFrameSize(width, height);
        return (runtime, sink, clock);
    }

    [Fact]
    public void UnboundKey_FallsThroughToNativeInput()
    {
        var (runtime, sink, _) = Create("""[{ "key": "F", "type": "tap", "at": [0.5, 0.5] }]""");

        Assert.False(runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None));
        Assert.Empty(sink.Events);
    }

    [Fact]
    public void EditedWorkingCopy_RecompilesAndSwapsTriggers()
    {
        var original = KeymapTestKit.Load("""
        {
          "version": 1,
          "name": "working copy",
          "canvas": { "mode": "normalized" },
          "randomOffset": false,
          "bindings": [{ "key": "F", "type": "tap", "at": [0.5, 0.5], "duration": 20 }]
        }
        """);
        Assert.NotNull(original.Profile);
        Assert.NotNull(original.Compiled);

        // The editor dumps a working copy, mutates it, then recompiles. The file on disk is not
        // involved in this path; the runtime only sees the newly compiled profile.
        var working = KeymapLoader.LoadJson(KeymapWriter.Serialize(original.Profile!)).Profile!;
        working.Bindings![0].Key = "G";
        var edited = KeymapLoader.LoadJson(KeymapWriter.Serialize(working));
        Assert.True(edited.IsValid, string.Join(Environment.NewLine, edited.Issues));
        Assert.NotNull(edited.Compiled);

        var sink = new RecordingInputSink();
        var runtime = new KeymapRuntime(sink);
        runtime.SetProfile(original.Compiled);
        runtime.SetFrameSize(1000, 500);

        var f = KeymapTestKit.Vk("F");
        var g = KeymapTestKit.Vk("G");
        Assert.True(runtime.KeyDown(f, KeymapModifiers.None));
        runtime.KeyUp(f, KeymapModifiers.None);

        runtime.SetProfile(edited.Compiled);
        Assert.False(runtime.KeyDown(f, KeymapModifiers.None));
        Assert.True(runtime.KeyDown(g, KeymapModifiers.None));
        Assert.Equal(2, sink.Touches("Down").Length);
    }

    [Fact]
    public void TapWithoutHold_ReleasesAfterDuration()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "Space", "type": "tap", "at": [0.5, 0.5], "duration": 50 }]""");

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("Space"), KeymapModifiers.None));
        Assert.Single(sink.Touches("Down"));

        clock.Advance(49);
        runtime.Tick();
        Assert.Empty(sink.Touches("Up"));

        clock.Advance(1);
        runtime.Tick();
        var up = Assert.Single(sink.Touches("Up"));
        Assert.Contains("0 500,250", up);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void TapWithHold_ReleasesOnKeyUp()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "Space", "type": "tap", "at": [0.5, 0.5], "duration": 20, "hold": true }]""");

        runtime.KeyDown(KeymapTestKit.Vk("Space"), KeymapModifiers.None);
        clock.Advance(500);
        runtime.Tick();
        Assert.Empty(sink.Touches("Up"));

        Assert.True(runtime.KeyUp(KeymapTestKit.Vk("Space"), KeymapModifiers.None));
        Assert.Single(sink.Touches("Up"));
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void AutoRepeat_IgnoresKeyboardAutoRepeat()
    {
        var (runtime, sink, _) = Create(
            """[{ "key": "F", "type": "tap", "at": [0.5, 0.5], "duration": 20, "hold": true }]""");

        var key = KeymapTestKit.Vk("F");
        runtime.KeyDown(key, KeymapModifiers.None);
        runtime.KeyDown(key, KeymapModifiers.None);
        runtime.KeyDown(key, KeymapModifiers.None);

        Assert.Single(sink.Touches("Down"));
    }

    [Fact]
    public void Swipe_InterpolatesAndAutoReleases()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "F", "type": "swipe", "from": [0.1, 0.1], "to": [0.9, 0.9], "duration": 100, "steps": 4 }]""",
            width: 100,
            height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("F"), KeymapModifiers.None);
        Assert.Equal("touch Down 0 10,10 100x100 drop=False", sink.Events[0]);

        clock.Advance(25);
        runtime.Tick();
        clock.Advance(25);
        runtime.Tick();
        clock.Advance(25);
        runtime.Tick();
        clock.Advance(25);
        runtime.Tick();

        var moves = sink.Touches("Move");
        Assert.Equal(4, moves.Length);
        Assert.Contains("30,30", moves[0]);
        Assert.Contains("50,50", moves[1]);
        Assert.Contains("69,69", moves[2]);
        Assert.Contains("89,89", moves[3]);
        Assert.Single(sink.Touches("Up"));
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void SwipeWithHold_StaysDownUntilKeyUp()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "W", "type": "swipe", "from": [0.1, 0.1], "to": [0.1, 0.9], "duration": 50, "hold": true }]""",
            width: 100,
            height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        clock.Advance(100);
        runtime.Tick();
        Assert.NotEmpty(sink.Touches("Move"));
        Assert.Empty(sink.Touches("Up"));

        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        Assert.Single(sink.Touches("Up"));
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void TapRepeat_RepeatsUntilRelease()
    {
        var (runtime, sink, clock) = Create(
            """[{ "key": "R", "type": "tap", "at": [0.5, 0.5], "duration": 40, "repeat": true, "interval": 80 }]""");

        runtime.KeyDown(KeymapTestKit.Vk("R"), KeymapModifiers.None);
        Assert.Single(sink.Touches("Down"));

        clock.Advance(40);
        runtime.Tick();
        Assert.Single(sink.Touches("Up"));

        clock.Advance(40);
        runtime.Tick();
        Assert.Equal(2, sink.Touches("Down").Length);

        clock.Advance(40);
        runtime.Tick();
        Assert.Equal(2, sink.Touches("Up").Length);

        runtime.KeyUp(KeymapTestKit.Vk("R"), KeymapModifiers.None);
        Assert.Equal(2, sink.Touches("Down").Length);
        Assert.Equal(2, sink.Touches("Up").Length);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void Macro_WaitsAndRunsStepsInOrder()
    {
        var (runtime, sink, clock) = Create("""
        [{
          "key": "1",
          "type": "macro",
          "steps": [
            { "type": "tap", "at": [0.1, 0.1], "duration": 20 },
            { "wait": 100 },
            { "type": "tap", "at": [0.2, 0.2], "duration": 20 }
          ]
        }]
        """, width: 100, height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("1"), KeymapModifiers.None);
        Assert.Single(sink.Touches("Down"));

        clock.Advance(20);
        runtime.Tick();
        Assert.Single(sink.Touches("Up"));

        clock.Advance(79);
        runtime.Tick();
        Assert.Single(sink.Touches("Down"));

        clock.Advance(1);
        runtime.Tick();
        Assert.Equal(2, sink.Touches("Down").Length);

        clock.Advance(20);
        runtime.Tick();
        Assert.Equal(2, sink.Touches("Up").Length);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void Macro_ContinuesAfterKeyRelease()
    {
        var (runtime, sink, clock) = Create("""
        [{
          "key": "1", "type": "macro",
          "steps": [
            { "type": "tap", "at": [0.1, 0.1], "duration": 20 },
            { "wait": 50 },
            { "type": "tap", "at": [0.2, 0.2], "duration": 20 }
          ]
        }]
        """, width: 100, height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("1"), KeymapModifiers.None);
        runtime.KeyUp(KeymapTestKit.Vk("1"), KeymapModifiers.None);
        clock.Advance(100);
        runtime.Tick();

        Assert.Equal(2, sink.Touches("Down").Length);
        clock.Advance(20);
        runtime.Tick();
        Assert.Equal(2, sink.Touches("Up").Length);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void WhenShift_OnlyMatchesWhenShiftIsHeld()
    {
        var (runtime, _, _) = Create(
            """[{ "key": "F", "type": "tap", "at": [0.5, 0.5], "when": "shift" }]""");

        Assert.False(runtime.KeyDown(KeymapTestKit.Vk("F"), KeymapModifiers.None));
        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("F"), KeymapModifiers.Shift));
        runtime.KeyUp(KeymapTestKit.Vk("F"), KeymapModifiers.Shift);
    }

    [Fact]
    public void SwitchKey_TogglesTheWholeKeymap()
    {
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "switch",
          "switchKey": "F12",
          "bindings": [{ "key": "F", "type": "tap", "at": [0.5, 0.5] }]
        }
        """);
        var sink = new RecordingInputSink();
        var clock = new TestClock();
        var run = new KeymapRuntime(sink, clock: clock.Read);
        run.SetProfile(profile);
        run.SetFrameSize(1000, 500);

        var switchKey = KeymapTestKit.Vk("F12");
        var f = KeymapTestKit.Vk("F");

        Assert.True(run.KeyDown(f, KeymapModifiers.None));
        run.KeyUp(f, KeymapModifiers.None);
        Assert.True(run.Options.Enabled);

        Assert.True(run.KeyDown(switchKey, KeymapModifiers.None));
        Assert.False(run.Options.Enabled);
        Assert.True(run.KeyUp(switchKey, KeymapModifiers.None));

        Assert.False(run.KeyDown(f, KeymapModifiers.None));

        Assert.True(run.KeyDown(switchKey, KeymapModifiers.None));
        Assert.True(run.Options.Enabled);
        Assert.True(run.KeyDown(f, KeymapModifiers.None));
    }

    [Fact]
    public void MouseLook_StartsOnRightDeltaAndSendsNoBack()
    {
        var (runtime, sink, clock) = Create(
            "[]",
            """{ "right": { "type": "mouseLook", "sensitivity": 1.0, "pointer": 0, "center": [0.5, 0.5], "radius": [0.2, 0.26], "mode": "Recenter" } }""");

        Assert.True(runtime.MouseDown(PointerButton.Right, 10, 10));
        Assert.Empty(sink.Events);

        Assert.True(runtime.AddLookDelta(10, 0));
        clock.Advance(8);
        runtime.Tick();

        Assert.Contains(sink.Events, e => e.StartsWith("touch Down 0 500,250", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Move 0 ", StringComparison.Ordinal));
        Assert.DoesNotContain(sink.Events, e => e.StartsWith("back ", StringComparison.Ordinal));

        Assert.True(runtime.MouseUp(PointerButton.Right, 10, 10));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up 0 ", StringComparison.Ordinal));
        Assert.DoesNotContain(sink.Events, e => e.StartsWith("back ", StringComparison.Ordinal));
        Assert.False(runtime.IsLooking);
    }

    [Fact]
    public void MouseLook_ShortRightClickDoesNotSendBack()
    {
        var (runtime, sink, clock) = Create(
            "[]",
            """{ "right": { "type": "mouseLook", "pointer": 0 } }""");

        runtime.MouseDown(PointerButton.Right, 10, 10);
        clock.Advance(100);
        runtime.MouseUp(PointerButton.Right, 10, 10);

        Assert.Empty(sink.Events);
    }

    [Fact]
    public void MouseWheel_UsesProfileMultiplier()
    {
        var (runtime, sink, _) = Create("[]", """{ "wheel": { "type": "wheel", "dy": -1.0 } }""");

        Assert.True(runtime.Wheel(1, 500, 250));
        Assert.Contains(sink.Events, e => e.StartsWith("scroll 500,250 1000x500 h=0 v=-1", StringComparison.Ordinal));
    }

    [Fact]
    public void MouseLeft_CanBeRemappedToTap()
    {
        var (runtime, sink, _) = Create(
            "[]",
            """{ "left": { "type": "tap", "at": [0.5, 0.5], "duration": 40, "hold": true } }""");

        Assert.True(runtime.MouseDown(PointerButton.Left, 10, 10));
        Assert.Single(sink.Touches("Down"));
        Assert.True(runtime.MouseUp(PointerButton.Left, 10, 10));
        Assert.Single(sink.Touches("Up"));
    }

    [Fact]
    public void KeyAndTextActions_AreInjectedDirectly()
    {
        var (runtime, sink, _) = Create("""
        [
          { "key": "F1", "type": "key", "keycode": "HOME" },
          { "key": "F2", "type": "text", "text": "你好 🎮" }
        ]
        """);

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("F1"), KeymapModifiers.None));
        Assert.Contains(sink.Events, e => e.StartsWith("key Down 3", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.StartsWith("key Up 3", StringComparison.Ordinal));

        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("F2"), KeymapModifiers.None));
        var clipboard = Assert.Single(sink.Clipboards);
        Assert.Equal((0UL, true, "你好 🎮"), clipboard);
    }

    [Fact]
    public void AutoPointerAllocation_AvoidsCollisions()
    {
        var (runtime, sink, _) = Create("""
        [
          { "key": "W", "type": "tap", "at": [0.2, 0.2], "hold": true },
          { "key": "S", "type": "tap", "at": [0.4, 0.4], "hold": true }
        ]
        """);

        runtime.KeyDown(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        runtime.KeyDown(KeymapTestKit.Vk("S"), KeymapModifiers.None);

        var downs = sink.Touches("Down");
        Assert.Equal(2, downs.Length);
        Assert.Contains("touch Down 0 ", downs[0]);
        Assert.Contains("touch Down 1 ", downs[1]);
        Assert.Equal(2, runtime.ActivePointers);

        runtime.KeyUp(KeymapTestKit.Vk("W"), KeymapModifiers.None);
        runtime.KeyUp(KeymapTestKit.Vk("S"), KeymapModifiers.None);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void SetFrameSize_ReleasesActivePointers()
    {
        var (runtime, sink, _) = Create(
            """[{ "key": "F", "type": "tap", "at": [0.5, 0.5], "hold": true }]""");

        runtime.KeyDown(KeymapTestKit.Vk("F"), KeymapModifiers.None);
        Assert.Single(sink.Touches("Down"));

        runtime.SetFrameSize(800, 400);
        Assert.Single(sink.Touches("Up"));
        Assert.Equal(0, runtime.ActivePointers);
        Assert.False(runtime.KeyUp(KeymapTestKit.Vk("F"), KeymapModifiers.None));
    }

    [Fact]
    public void ReleaseAll_StopsPointersAndHeldActions()
    {
        var (runtime, sink, _) = Create("""
        [
          { "key": "F", "type": "tap", "at": [0.5, 0.5], "hold": true }
        ]
        """);

        runtime.KeyDown(KeymapTestKit.Vk("F"), KeymapModifiers.None);
        Assert.Equal(1, runtime.ActivePointers);

        runtime.ReleaseAll();
        Assert.Equal(0, runtime.ActivePointers);
        Assert.Single(sink.Touches("Up"));
    }

    [Fact]
    public void Status_ShowsHeldKeys()
    {
        var (runtime, _, _) = Create("""
        [
          { "key": "F", "type": "tap", "at": [0.5, 0.5], "hold": true }
        ]
        """);

        Assert.Equal("键位 测试", runtime.Status.Describe());
        runtime.KeyDown(KeymapTestKit.Vk("F"), KeymapModifiers.None);

        var status = runtime.Status;
        Assert.Contains("F", status.HeldKeys);
        Assert.Contains("按 F", status.Describe());
    }

    [Fact]
    public void PointerPool_ReservesLookPointer()
    {
        var pool = new PointerPool(reserved: 0);

        Assert.True(pool.TryAcquire(-1, out var first));
        Assert.Equal(1, first);
        Assert.False(pool.TryAcquire(0, out _));
        Assert.True(pool.TryAcquire(5, out var explicitPointer));
        Assert.Equal(5, explicitPointer);
        Assert.Equal(2, pool.ActiveCount);

        pool.ReleaseAll();
        Assert.Equal(0, pool.ActiveCount);
        Assert.False(pool.IsUsed(1));
        Assert.True(pool.IsUsed(0));
    }

    [Fact]
    public void ManyBindings_RepeatedPressRelease_DoesNotLeakPointers()
    {
        var (runtime, sink, _) = Create(
            """
            [
              { "key": "F1", "type": "tap", "at": [0.1, 0.1], "hold": true },
              { "key": "F2", "type": "tap", "at": [0.2, 0.2], "hold": true },
              { "key": "F3", "type": "tap", "at": [0.3, 0.3], "hold": true },
              { "key": "F4", "type": "tap", "at": [0.4, 0.4], "hold": true },
              { "key": "F5", "type": "tap", "at": [0.5, 0.5], "hold": true },
              { "key": "F6", "type": "tap", "at": [0.6, 0.6], "hold": true },
              { "key": "F7", "type": "tap", "at": [0.7, 0.7], "hold": true },
              { "key": "F8", "type": "tap", "at": [0.8, 0.8], "hold": true }
            ]
            """,
            """{ "right": { "type": "mouseLook", "pointer": 0 } }""");

        var keys = Enumerable.Range(1, 8).Select(index => KeymapTestKit.Vk("F" + index)).ToArray();
        const int cycles = 40;

        for (var cycle = 0; cycle < cycles; cycle++)
        {
            foreach (var key in keys)
            {
                Assert.True(runtime.KeyDown(key, KeymapModifiers.None));
            }

            Assert.Equal(8, runtime.ActivePointers);

            foreach (var key in keys)
            {
                Assert.True(runtime.KeyUp(key, KeymapModifiers.None));
            }

            Assert.Equal(0, runtime.ActivePointers);
            runtime.Tick();
        }

        Assert.Equal(8 * cycles, sink.Touches("Down").Length);
        Assert.Equal(8 * cycles, sink.Touches("Up").Length);
        Assert.Equal(0, runtime.ActivePointers);
    }

    [Fact]
    public void ReleaseAll_StopsActiveMacro()
    {
        var (runtime, sink, clock) = Create("""
        [{
          "key": "1", "type": "macro",
          "steps": [
            { "type": "tap", "at": [0.1, 0.1], "duration": 20 },
            { "wait": 100 },
            { "type": "tap", "at": [0.2, 0.2], "duration": 20 }
          ]
        }]
        """, width: 100, height: 100);

        runtime.KeyDown(KeymapTestKit.Vk("1"), KeymapModifiers.None);
        Assert.Single(sink.Touches("Down"));

        runtime.ReleaseAll();
        Assert.Single(sink.Touches("Up"));
        Assert.Equal(0, runtime.ActivePointers);

        clock.Advance(200);
        runtime.Tick();
        Assert.Single(sink.Touches("Down"));
        Assert.Equal(0, runtime.ActivePointers);
    }
}
