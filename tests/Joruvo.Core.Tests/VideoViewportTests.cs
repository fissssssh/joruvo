using Joruvo.Core.Media;

namespace Joruvo.Core.Tests;

public sealed class VideoViewportTests
{
    [Fact]
    public void LandscapeVideo_FitsTheBoxWithoutLetterboxing()
    {
        var size = VideoViewport.FitToBox(1920, 1080, 1.0, 1.0, 1600, 900);

        Assert.Equal(1600, size.Width, 3);
        Assert.Equal(900, size.Height, 3);
        Assert.Equal(1920.0 / 1080.0, size.Width / size.Height, 6);
    }

    [Fact]
    public void PortraitVideo_IsCappedByHeight()
    {
        var size = VideoViewport.FitToBox(1080, 1920, 1.0, 1.0, 1600, 1000);

        Assert.Equal(562.5, size.Width, 3);
        Assert.Equal(1000, size.Height, 3);
        Assert.Equal(1080.0 / 1920.0, size.Width / size.Height, 6);
    }

    [Fact]
    public void SmallVideo_KeepsNativePixelSize()
    {
        var size = VideoViewport.FitToBox(320, 180, 1.0, 1.0, 1920, 1040);

        Assert.Equal(320, size.Width, 3);
        Assert.Equal(180, size.Height, 3);
    }

    [Fact]
    public void AllowUpscale_FillsTheBoxWhenRequested()
    {
        var size = VideoViewport.FitToBox(320, 180, 1.0, 1.0, 1920, 1080, allowUpscale: true);

        Assert.Equal(1920, size.Width, 3);
        Assert.Equal(1080, size.Height, 3);
    }

    [Fact]
    public void DpiScale_MapsVideoPixelsToOnePhysicalPixel()
    {
        // At 150% scaling, a 1920x1080 video wants 1280x720 DIPs and is then capped.
        var size = VideoViewport.FitToBox(1920, 1080, 1.5, 1.5, 1000, 1000);

        Assert.Equal(1000, size.Width, 3);
        Assert.Equal(562.5, size.Height, 3);
    }

    [Fact]
    public void InvalidInputs_AreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoViewport.FitToBox(0, 1080, 1, 1, 100, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoViewport.FitToBox(1920, 1080, 0, 1, 100, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoViewport.FitToBox(1920, 1080, 1, 1, 0, 100));
    }

    [Fact]
    public void WidthAndHeightConversions_KeepAspect()
    {
        const double aspect = 1080.0 / 1920.0;

        Assert.Equal(1000, VideoViewport.HeightForWidth(562.5, aspect), 3);
        Assert.Equal(562.5, VideoViewport.WidthForHeight(1000, aspect), 3);
    }

    [Fact]
    public void FitInside_LetterboxesWideVideoInASquareBox()
    {
        var rect = VideoViewport.FitInside(1920, 1080, 1000, 1000);

        Assert.Equal(0, rect.Left, 3);
        Assert.Equal(218.75, rect.Top, 3);
        Assert.Equal(1000, rect.Width, 3);
        Assert.Equal(562.5, rect.Height, 3);
        Assert.Equal(1000, rect.Right, 3);
        Assert.Equal(781.25, rect.Bottom, 3);
    }

    [Fact]
    public void FitInside_PillarboxesTallVideoInAWideBox()
    {
        // 16:10 content on a 16:9 screen is narrower than the box: bars on left and right.
        var rect = VideoViewport.FitInside(1920, 1200, 1920, 1080);

        Assert.Equal(1080, rect.Height, 3);
        Assert.Equal(1728, rect.Width, 3);
        Assert.Equal(96, rect.Left, 3);
        Assert.Equal(0, rect.Top, 3);
    }

    [Fact]
    public void FitInside_ExactAspectFillsTheBox()
    {
        var rect = VideoViewport.FitInside(1920, 1080, 3840, 2160);

        Assert.Equal(0, rect.Left, 3);
        Assert.Equal(0, rect.Top, 3);
        Assert.Equal(3840, rect.Width, 3);
        Assert.Equal(2160, rect.Height, 3);
    }

    [Fact]
    public void FitInside_KeepsNativeSizeWithoutUpscaling()
    {
        var rect = VideoViewport.FitInside(320, 180, 1920, 1080, allowUpscale: false);

        Assert.Equal(320, rect.Width, 3);
        Assert.Equal(180, rect.Height, 3);
        Assert.Equal(800, rect.Left, 3);
        Assert.Equal(450, rect.Top, 3);
    }

    [Fact]
    public void FitInside_RejectsInvalidInputs()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoViewport.FitInside(0, 1080, 100, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoViewport.FitInside(1920, 1080, 0, 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => VideoViewport.FitInside(1920, 1080, 100, double.NaN));
    }
}
