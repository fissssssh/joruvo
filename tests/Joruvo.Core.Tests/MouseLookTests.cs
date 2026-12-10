using Joruvo.Input;

namespace Joruvo.Core.Tests;

public sealed class MouseLookTests
{
    [Fact]
    public void Recenter_LiftsAndPressesAtCenter()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions
        {
            Mode = MouseLookMode.Recenter,
            RecenterCooldownMs = 0,
            Sensitivity = 1,
            StepPixels = 0,
            CenterX = 0.5,
            CenterY = 0.5,
            RadiusX = 0.25,
            RadiusY = 0.25,
        };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 1000));
        controller.Activate();
        controller.AddDelta(100, 0);
        controller.Flush();
        controller.AddDelta(1000, 0);
        controller.Flush();
        controller.Deactivate();

        Assert.Equal(
            new[]
            {
                "down 0 500,500 1000x1000",
                "move 0 600,500 1000x1000",
                "move 0 750,500 1000x1000",
                "up 0 750,500 1000x1000",
                "down 0 500,500 1000x1000",
                // The overshoot beyond the circle is carried into the fresh press instead of
                // being lost, so a fast flick keeps its full rotation.
                "move 0 750,500 1000x1000",
                "up 0 750,500 1000x1000",
            },
            sink.Events);
        Assert.Equal(1, controller.RecenterCount);
        Assert.False(controller.IsActive);
    }

    [Fact]
    public void Clamp_DoesNotRecenter()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions
        {
            Mode = MouseLookMode.Clamp,
            Sensitivity = 1,
            StepPixels = 0,
            CenterX = 0.5,
            CenterY = 0.5,
            RadiusX = 0.25,
            RadiusY = 0.25,
        };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 1000));
        controller.Activate();
        controller.AddDelta(1000, 0);
        controller.Flush();
        controller.Deactivate();

        Assert.Equal(
            new[]
            {
                "down 0 500,500 1000x1000",
                "move 0 750,500 1000x1000",
                "up 0 750,500 1000x1000",
            },
            sink.Events);
        Assert.Equal(0, controller.RecenterCount);
    }

    [Fact]
    public void SensitivityBelowOne_EmitsEvenlySpacedPixelSteps()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions
        {
            Mode = MouseLookMode.Clamp,
            Sensitivity = 0.5,
            StepPixels = 0,
            CenterX = 0.5,
            CenterY = 0.5,
            RadiusX = 0.25,
            RadiusY = 0.25,
        };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 1000));
        controller.Activate();
        for (var i = 0; i < 5; i++)
        {
            // One raw count at sensitivity 0.5 moves the virtual finger half a pixel. Rounding
            // half away from zero emits at counts 1/3/5; banker's rounding produced 0/1/2,2,2,
            // i.e. two quick pixels followed by a long pause, which looked like camera judder.
            controller.AddDelta(1, 0);
            controller.Flush();
        }

        controller.Deactivate();

        Assert.Equal(
            new[]
            {
                "down 0 500,500 1000x1000",
                "move 0 501,500 1000x1000",
                "move 0 502,500 1000x1000",
                "move 0 503,500 1000x1000",
                "up 0 503,500 1000x1000",
            },
            sink.Events);
    }

    [Fact]
    public void Rebase_LiftsAndPressesAtTheCameraCentre()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions
        {
            Mode = MouseLookMode.Clamp,
            Sensitivity = 1,
            StepPixels = 0,
            CenterX = 0.5,
            CenterY = 0.5,
            RadiusX = 0.25,
            RadiusY = 0.25,
        };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 1000));
        controller.Activate();
        controller.AddDelta(10, 0);
        controller.Flush();
        controller.Rebase();
        controller.AddDelta(5, 0);
        controller.Flush();
        controller.Deactivate();

        Assert.Equal(
            new[]
            {
                "down 0 500,500 1000x1000",
                "move 0 510,500 1000x1000",
                // Android canceled the injected stream when the phone screen was touched. The
                // rebase ends the stale gesture where it stopped and starts a fresh one at the
                // camera centre; the next MOVE carries the same delta, so the view does not jump.
                "up 0 510,500 1000x1000",
                "down 0 500,500 1000x1000",
                "move 0 505,500 1000x1000",
                "up 0 505,500 1000x1000",
            },
            sink.Events);
    }

    [Fact]
    public void Clamp_ShrinksCircleToFitTheScreenInsteadOfUsingTheScreenEdge()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions
        {
            Mode = MouseLookMode.Clamp,
            Sensitivity = 1,
            StepPixels = 0,
            CenterX = 0.9,
            CenterY = 0.5,
            RadiusX = 0.3,
            RadiusY = 0.2,
        };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 500));
        controller.Activate();
        controller.AddDelta(-2000, 0);
        controller.Flush();
        controller.Deactivate();

        // Center 900, right room 99 -> the ellipse shrinks to radius 99. The left boundary is
        // 801 (center - fitted radius), not 600 (configured radius) and not 0 (screen edge).
        Assert.Contains("move 0 801,250 1000x500", sink.Events);
    }

    [Fact]
    public void InvertY_ChangesVerticalDirection()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions
        {
            Mode = MouseLookMode.Clamp,
            Sensitivity = 1,
            StepPixels = 0,
            InvertY = true,
            CenterX = 0.5,
            CenterY = 0.5,
            RadiusX = 0.25,
            RadiusY = 0.25,
        };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 1000));
        controller.Activate();
        controller.AddDelta(0, 100);
        controller.Flush();
        controller.Deactivate();

        Assert.Equal("move 0 500,400 1000x1000", sink.Events[1]);
    }

    [Fact]
    public void StepPixels_SplitsFastMovementIntoSeveralMoves()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions
        {
            Mode = MouseLookMode.Clamp,
            Sensitivity = 1,
            StepPixels = 5,
            CenterX = 0.5,
            CenterY = 0.5,
            RadiusX = 0.25,
            RadiusY = 0.25,
        };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 1000));
        controller.Activate();
        controller.AddDelta(12, 0);
        controller.Flush();
        controller.Deactivate();

        Assert.Equal(
            new[]
            {
                "down 0 500,500 1000x1000",
                "move 0 504,500 1000x1000",
                "move 0 508,500 1000x1000",
                "move 0 512,500 1000x1000",
                "up 0 512,500 1000x1000",
            },
            sink.Events);
    }

    [Fact]
    public void SetScreen_WhileActive_ReleasesTheFinger()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions { CenterX = 0.5, CenterY = 0.5, StepPixels = 0 };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 1000));
        controller.Activate();
        controller.SetScreen(new PixelSize(800, 600));

        Assert.False(controller.IsActive);
        Assert.Equal("move 0 500,468 1000x1000", sink.Events[^2]);
        Assert.Equal("up 0 500,468 1000x1000", sink.Events[^1]);
    }

    [Fact]
    public void ReleaseWithoutMovement_AddsTapGuardDragBeforeUp()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions { CenterX = 0.5, CenterY = 0.5, StepPixels = 0 };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 1000));
        controller.Activate();
        controller.Deactivate();

        Assert.Equal(
            new[]
            {
                "down 0 500,500 1000x1000",
                "move 0 500,468 1000x1000",
                "up 0 500,468 1000x1000",
            },
            sink.Events);
    }

    [Fact]
    public void TakeCounters_ReportsInjectedMovesAndResetsTheSample()
    {
        var sink = new RecordingSink();
        var options = new MouseLookOptions
        {
            Mode = MouseLookMode.Clamp,
            Sensitivity = 1,
            StepPixels = 0,
            CenterX = 0.5,
            CenterY = 0.5,
            RadiusX = 0.25,
            RadiusY = 0.25,
        };
        var controller = new MouseLookController(sink, options);

        controller.SetScreen(new PixelSize(1000, 1000));
        controller.Activate();
        controller.AddDelta(10, 0);
        controller.Flush();
        controller.AddDelta(10, 0);
        controller.Flush();

        var counters = controller.TakeCounters();
        Assert.Equal(2, counters.Flushes);
        Assert.Equal(2, counters.Moves);
        Assert.Equal(0, counters.Recenters);

        var reset = controller.TakeCounters();
        Assert.Equal(0, reset.Flushes);
        Assert.Equal(0, reset.Moves);
    }

    private sealed class RecordingSink : ITouchSink
    {
        public List<string> Events { get; } = [];

        public void TouchDown(int pointerId, int x, int y, int screenWidth, int screenHeight)
        {
            Events.Add($"down {pointerId} {x},{y} {screenWidth}x{screenHeight}");
        }

        public void TouchMove(int pointerId, int x, int y, int screenWidth, int screenHeight)
        {
            Events.Add($"move {pointerId} {x},{y} {screenWidth}x{screenHeight}");
        }

        public void TouchUp(int pointerId, int x, int y, int screenWidth, int screenHeight)
        {
            Events.Add($"up {pointerId} {x},{y} {screenWidth}x{screenHeight}");
        }
    }
}
