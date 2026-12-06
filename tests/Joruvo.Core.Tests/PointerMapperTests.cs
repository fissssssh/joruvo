using Joruvo.Input;

namespace Joruvo.Core.Tests;

public sealed class PointerMapperTests
{
    [Fact]
    public void SameAspect_MapsOneToOne()
    {
        var result = PointerMapper.Map(100, 200, 1000, 500, 1000, 500);

        Assert.Equal(100, result.X);
        Assert.Equal(200, result.Y);
        Assert.True(result.Inside);
    }

    [Fact]
    public void LetterboxTopBottom_MapsIntoTheVideoRectangle()
    {
        // 1000x500 video inside a square surface: the video occupies y=250..750.
        var result = PointerMapper.Map(100, 300, 1000, 500, 1000, 1000);

        Assert.Equal(100, result.X);
        Assert.Equal(50, result.Y);
        Assert.True(result.Inside);
    }

    [Fact]
    public void Pillarbox_MapsIntoTheVideoRectangle()
    {
        // 500x500 video inside a 1000x500 surface: the video occupies x=250..750.
        var result = PointerMapper.Map(260, 100, 500, 500, 1000, 500);

        Assert.Equal(10, result.X);
        Assert.Equal(100, result.Y);
        Assert.True(result.Inside);
    }

    [Fact]
    public void OutsideTheVideoRectangle_ClampsAndReportsOutside()
    {
        var top = PointerMapper.Map(100, 10, 1000, 500, 1000, 1000);
        Assert.Equal(0, top.Y);
        Assert.False(top.Inside);

        var bottom = PointerMapper.Map(100, 999, 1000, 500, 1000, 1000);
        Assert.Equal(499, bottom.Y);
        Assert.False(bottom.Inside);
    }

    [Fact]
    public void RightAndBottomEdges_ClampToTheLastPixel()
    {
        var result = PointerMapper.Map(1000, 500, 1000, 500, 1000, 500);

        Assert.Equal(999, result.X);
        Assert.Equal(499, result.Y);
        Assert.False(result.Inside);
    }

    [Fact]
    public void ZeroSurface_ReturnsOriginOutside()
    {
        var result = PointerMapper.Map(10, 10, 100, 100, 0, 0);

        Assert.Equal(0, result.X);
        Assert.Equal(0, result.Y);
        Assert.False(result.Inside);
    }

    [Fact]
    public void InvalidFrame_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PointerMapper.Map(0, 0, 0, 500, 1000, 1000));
    }
}
