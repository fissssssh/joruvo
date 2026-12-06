using Joruvo.Media;

namespace Joruvo.Media.Tests;

public sealed class HudOverlayTests
{
    [Fact]
    public void Clamp_keeps_markers_inside_the_video()
    {
        var clamped = new HudOverlayItem(-0.2, 1.4, "edge", HudOverlayShape.Button, 0.9, 0.9, 2, 2, 1.4, -0.3)
            .Clamp();

        Assert.Equal(0, clamped.X);
        Assert.Equal(1, clamped.Y);
        Assert.Equal(0.45, clamped.RadiusX, 4);
        Assert.Equal(0.45, clamped.RadiusY, 4);
        Assert.Equal(1, clamped.Width, 4);
        Assert.Equal(0, clamped.Height, 4);
    }

    [Fact]
    public void Box_is_only_present_when_both_dimensions_are_positive()
    {
        Assert.False(new HudOverlayItem(0.5, 0.5, "a", HudOverlayShape.Button).HasBox);
        Assert.False(new HudOverlayItem(0.5, 0.5, "a", HudOverlayShape.Button, Width: 0.2).HasBox);
        Assert.True(new HudOverlayItem(0.5, 0.5, "a", HudOverlayShape.Button, Width: 0.2, Height: 0.1).HasBox);
    }

    [Fact]
    public void Path_target_is_only_present_when_finite()
    {
        Assert.False(new HudOverlayItem(0.5, 0.5, "a", HudOverlayShape.Path).HasTarget);
        Assert.True(new HudOverlayItem(0.5, 0.5, "a", HudOverlayShape.Path, ToX: 0.7, ToY: 0.3).HasTarget);
    }

    [Fact]
    public void Key_caption_falls_back_to_the_label()
    {
        Assert.Equal("W", new HudOverlayItem(0.5, 0.5, "W", HudOverlayShape.Button).KeyCaption);
        Assert.Equal("M1", new HudOverlayItem(0.5, 0.5, "开火", HudOverlayShape.Button, Caption: "M1").KeyCaption);
        Assert.Equal("C", new HudOverlayItem(0.5, 0.5, "蹲", HudOverlayShape.Button, Caption: "C").KeyCaption);
    }

    [Fact]
    public void Snapshot_keeps_an_optional_overlay()
    {
        var snapshot = new HudSnapshot("t", null, null, true, 1.0,
        [
            new HudOverlayItem(0.2, 0.3, "W", HudOverlayShape.Button),
        ]);

        Assert.NotNull(snapshot.Overlay);
        Assert.Single(snapshot.Overlay!);
        Assert.Null(HudSnapshot.Hidden.Overlay);
    }
}
