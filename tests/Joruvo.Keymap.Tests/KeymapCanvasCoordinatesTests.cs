using Joruvo.Keymap;

namespace Joruvo.Keymap.Tests;

public sealed class KeymapCanvasCoordinatesTests
{
    [Fact]
    public void Absolute_canvas_points_convert_to_normalized()
    {
        var profile = new KeymapProfile
        {
            Name = "absolute",
            Canvas = new KeymapCanvas { Mode = "absolute", Width = 1920, Height = 1080 },
        };

        var point = KeymapCanvasCoordinates.ToNormalized(profile, new[] { 960.0, 540.0 });
        Assert.NotNull(point);
        Assert.Equal(0.5, point!.Value.X, 6);
        Assert.Equal(0.5, point.Value.Y, 6);

        var back = KeymapCanvasCoordinates.ToProfile(profile, new KeymapPoint(0.25, 0.75));
        Assert.Equal(480, back[0], 3);
        Assert.Equal(810, back[1], 3);
    }

    [Fact]
    public void Normalized_canvas_points_stay_normalized()
    {
        var profile = new KeymapProfile
        {
            Name = "normalized",
            Canvas = new KeymapCanvas { Mode = "normalized" },
        };

        var point = KeymapCanvasCoordinates.ToNormalized(profile, new[] { 0.2, 0.8 });
        Assert.NotNull(point);
        Assert.Equal(0.2, point!.Value.X, 6);
        Assert.Equal(0.8, point.Value.Y, 6);
        Assert.Equal(new[] { 0.25, 0.75 }, KeymapCanvasCoordinates.ToProfile(profile, new KeymapPoint(0.25, 0.75)));
    }

    [Fact]
    public void DisplaySize_prefers_the_declared_absolute_size()
    {
        var absolute = new KeymapProfile
        {
            Canvas = new KeymapCanvas { Mode = "absolute", Width = 1920, Height = 1080 },
        };
        Assert.Equal((1920, 1080), KeymapCanvasCoordinates.DisplaySize(absolute));

        var normalized = new KeymapProfile { Canvas = new KeymapCanvas { Mode = "normalized" } };
        Assert.Equal((1280, 720), KeymapCanvasCoordinates.DisplaySize(normalized));
    }
}
