using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Core.Tests;

public sealed class InputRouterTests
{
    private sealed class FakeClock
    {
        public long Now { get; set; } = 1_000;

        public long Read() => Now;
    }

    private static InputRouter Create(out RecordingInputSink sink, out FakeClock clock, Action<InputRouterOptions>? configure = null)
    {
        sink = new RecordingInputSink();
        clock = new FakeClock();
        var options = new InputRouterOptions { MoveThrottleMs = 8, DragThresholdPixels = 3 };
        configure?.Invoke(options);
        var router = new InputRouter(sink, options, clock.Read);
        router.SetFrameSize(1000, 500);
        return router;
    }

    [Fact]
    public void Click_SendsDownAndUpAtThePressPoint()
    {
        var router = Create(out var sink, out _);

        Assert.True(router.Down(PointerButton.Left, 100, 100));
        Assert.True(router.Move(101, 101));
        Assert.True(router.Up(PointerButton.Left, 102, 102));

        Assert.Equal(2, sink.Events.Count);
        Assert.StartsWith("touch Down -1 100,100 1000x500 buttons=Primary action=Primary", sink.Events[0]);
        Assert.StartsWith("touch Up -1 100,100 1000x500 buttons=None action=Primary", sink.Events[1]);
    }

    [Fact]
    public void DragPastSlop_SendsMovesAndTheFinalPoint()
    {
        var router = Create(out var sink, out var clock);

        router.Down(PointerButton.Left, 100, 100);
        clock.Now += 10;
        router.Move(110, 100);
        clock.Now += 10;
        router.Move(120, 100);
        clock.Now += 10;
        router.Up(PointerButton.Left, 130, 100);

        Assert.Collection(
            sink.Events,
            e => Assert.StartsWith("touch Down", e),
            e => Assert.StartsWith("touch Move -1 110,100", e),
            e => Assert.StartsWith("touch Move -1 120,100", e),
            e => Assert.StartsWith("touch Move -1 130,100", e),
            e => Assert.StartsWith("touch Up -1 130,100", e));
    }

    [Fact]
    public void DragMove_IsThrottledAndFlushed()
    {
        var router = Create(out var sink, out var clock);

        router.Down(PointerButton.Left, 100, 100);
        clock.Now += 10;
        router.Move(200, 100);
        clock.Now += 2;
        router.Move(300, 100);
        clock.Now += 2;
        router.Move(400, 100);
        router.Flush();
        router.Up(PointerButton.Left, 400, 100);

        Assert.Equal(4, sink.Events.Count);
        Assert.StartsWith("touch Move -1 200,100", sink.Events[1]);
        Assert.StartsWith("touch Move -1 400,100", sink.Events[2]);
        Assert.StartsWith("touch Up -1 400,100", sink.Events[3]);
    }

    [Fact]
    public void RightButton_SendsBack()
    {
        var router = Create(out var sink, out _);

        Assert.True(router.Down(PointerButton.Right, 10, 10));
        Assert.True(router.Up(PointerButton.Right, 10, 10));

        Assert.Equal(new[] { "back Down", "back Up" }, sink.Events);
    }

    [Fact]
    public void MiddleAndSideButtons_SendSystemKeys()
    {
        var router = Create(out var sink, out _);

        router.Down(PointerButton.Middle, 0, 0);
        router.Down(PointerButton.X1, 0, 0);
        router.Down(PointerButton.X2, 0, 0);

        Assert.Contains($"key Down {AndroidKeyCode.Home} repeat=0 meta=0", sink.Events);
        Assert.Contains($"key Up {AndroidKeyCode.Home} repeat=0 meta=0", sink.Events);
        Assert.Contains($"key Down {AndroidKeyCode.AppSwitch} repeat=0 meta=0", sink.Events);
        Assert.Contains($"key Up {AndroidKeyCode.AppSwitch} repeat=0 meta=0", sink.Events);
        Assert.Contains("command ExpandNotificationPanel", sink.Events);
    }

    [Fact]
    public void CtrlCopyAndCut_UseClipboardCommands()
    {
        var router = Create(out var sink, out _);
        var ctrl = AndroidKeyMap.MetaFromModifiers(shift: false, control: true, alt: false, windows: false);

        Assert.True(router.KeyDown(VirtualKeys.C, ctrl));
        Assert.True(router.KeyUp(VirtualKeys.C, MetaState.None));
        Assert.True(router.KeyDown(VirtualKeys.X, ctrl));
        Assert.True(router.KeyUp(VirtualKeys.X, MetaState.None));

        Assert.Equal(new[] { "get-clipboard Copy", "get-clipboard Cut" }, sink.Events);
    }

    [Fact]
    public void CtrlShiftCopy_IsStillAKeyEvent()
    {
        var router = Create(out var sink, out _);
        var ctrlShift = AndroidKeyMap.MetaFromModifiers(shift: true, control: true, alt: false, windows: false);

        Assert.True(router.KeyDown(VirtualKeys.C, ctrlShift));
        Assert.True(router.KeyUp(VirtualKeys.C, ctrlShift));

        Assert.Contains($"key Down {AndroidKeyCode.C} repeat=0 meta={(uint)ctrlShift}", sink.Events);
        Assert.DoesNotContain(sink.Events, e => e.StartsWith("get-clipboard", StringComparison.Ordinal));
    }

    [Fact]
    public void LeftButtonAndWheelFallback_KeepsLeftClickAndWheelButDropsOtherInput()
    {
        var router = Create(out var sink, out _, o => o.NativeFallback = NativeInputKinds.LeftButtonAndWheel);

        Assert.True(router.Down(PointerButton.Left, 100, 100));
        Assert.True(router.Up(PointerButton.Left, 100, 100));
        Assert.True(router.Wheel(1, 50, 50));

        Assert.False(router.Down(PointerButton.Right, 10, 10));
        Assert.False(router.Down(PointerButton.Middle, 10, 10));
        Assert.False(router.Down(PointerButton.X1, 10, 10));
        Assert.False(router.Down(PointerButton.X2, 10, 10));
        Assert.False(router.KeyDown(VirtualKeys.W, MetaState.None));
        Assert.False(router.KeyUp(VirtualKeys.W, MetaState.None));

        Assert.Equal(3, sink.Events.Count); // left DOWN/UP + one scroll
        Assert.Contains(sink.Events, e => e.StartsWith("touch Down -1 ", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.StartsWith("touch Up -1 ", StringComparison.Ordinal));
        Assert.Contains(sink.Events, e => e.StartsWith("scroll ", StringComparison.Ordinal));
    }

    [Fact]
    public void Wheel_PassesNotchesIncludingSign()
    {
        var router = Create(out var sink, out _);

        router.Wheel(1, 10, 20);
        router.Wheel(-0.5, 10, 20);

        Assert.StartsWith("scroll 10,20 1000x500 h=0 v=1", sink.Events[0]);
        Assert.StartsWith("scroll 10,20 1000x500 h=0 v=-0.5", sink.Events[1]);
    }

    [Fact]
    public void Keyboard_TracksModifiersAndRepeat()
    {
        var router = Create(out var sink, out _);
        var shift = AndroidKeyMap.MetaFromModifiers(shift: true, control: false, alt: false, windows: false);

        Assert.True(router.KeyDown(VirtualKeys.W, shift));
        Assert.True(router.KeyDown(VirtualKeys.W, shift));
        Assert.True(router.KeyUp(VirtualKeys.W, MetaState.None));

        Assert.Equal(
            new[]
            {
                $"key Down {AndroidKeyCode.W} repeat=0 meta={(uint)shift}",
                $"key Down {AndroidKeyCode.W} repeat=1 meta={(uint)shift}",
                $"key Up {AndroidKeyCode.W} repeat=0 meta=0",
            },
            sink.Events);
    }

    [Fact]
    public void UnknownKey_IsNotConsumed()
    {
        var router = Create(out var sink, out _);

        Assert.False(router.KeyDown(0xFE, MetaState.None));
        Assert.Empty(sink.Events);
    }

    [Fact]
    public void NativeFallback_CanSwitchBetweenDirectAndKeymap()
    {
        var router = Create(out var sink, out _);

        Assert.True(router.KeyDown(VirtualKeys.W, MetaState.None));
        router.ReleaseAll();
        sink.Events.Clear();

        router.Options.NativeFallback = NativeInputKinds.LeftButtonAndWheel;
        Assert.False(router.KeyDown(VirtualKeys.W, MetaState.None));
        Assert.False(router.Down(PointerButton.Right, 10, 10));

        router.Options.NativeFallback = NativeInputKinds.All;
        Assert.True(router.KeyDown(VirtualKeys.W, MetaState.None));
        Assert.True(router.Down(PointerButton.Right, 10, 10));
    }

    [Fact]
    public void ReleaseAll_ReleasesHeldPointerAndKeys()
    {
        var router = Create(out var sink, out _);

        router.Down(PointerButton.Left, 100, 100);
        router.KeyDown(VirtualKeys.W, MetaState.None);
        router.ReleaseAll();

        Assert.Contains(sink.Events, e => e.StartsWith("touch Up -1 100,100"));
        Assert.Contains(sink.Events, e => e.StartsWith($"key Up {AndroidKeyCode.W}"));
        Assert.False(router.IsLeftDown);
    }

    [Fact]
    public void FrameSizeChange_ReleasesTheHeldPointer()
    {
        var router = Create(out var sink, out _);

        router.Down(PointerButton.Left, 100, 100);
        router.SetFrameSize(500, 1000);

        Assert.Contains(sink.Events, e => e.StartsWith("touch Up -1 100,100 1000x500"));
        Assert.False(router.IsLeftDown);
        Assert.Equal(500, router.FrameSize.Width);
        Assert.Equal(1000, router.FrameSize.Height);
    }

    [Fact]
    public void Commands_AreForwarded()
    {
        var router = Create(out var sink, out _);

        router.KeyCommand(ControlMessageType.RotateDevice);
        router.Tap(AndroidKeyCode.VolumeUp);

        Assert.Contains("command RotateDevice", sink.Events);
        Assert.Contains($"key Down {AndroidKeyCode.VolumeUp} repeat=0 meta=0", sink.Events);
    }
}
