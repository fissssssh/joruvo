using Joruvo.Core.Media;
using Joruvo.Media;

namespace Joruvo.Media.Tests;

public sealed class HudLayoutTests
{
    private const double LineHeight = 26;

    private static ViewportRect Video(int width, int height, double boxWidth, double boxHeight) =>
        VideoViewport.FitInside(width, height, boxWidth, boxHeight);

    [Fact]
    public void PortraitVideo_DocksStatusLineInLeftBar()
    {
        // 1080x2400 phone on a 2304x1440 monitor: the video is a narrow column, so the left bar is
        // huge and the telemetry line must live there instead of covering the picture.
        var video = Video(1080, 2400, 2304, 1440);
        var slot = HudLayout.PlaceStatusLine(video, 2304, 1440, 1.0, 520, LineHeight);

        Assert.Equal(HudBarSide.Left, slot.Side);
        Assert.True(slot.Docked);
        Assert.True(slot.Right <= video.Left);
        Assert.Equal(video.Top + HudLayout.Edge, slot.Top, 3);
        Assert.Equal(520, slot.Width, 3);
    }

    [Fact]
    public void WideVideo_DocksStatusLineInTopBar()
    {
        // 16:9 video on a 16:10 monitor letterboxes 72 px top and bottom; the line fits above.
        var video = Video(1920, 1080, 2304, 1440);
        var slot = HudLayout.PlaceStatusLine(video, 2304, 1440, 1.0, 520, LineHeight);

        Assert.Equal(HudBarSide.Top, slot.Side);
        Assert.True(slot.Bottom <= video.Top);
        Assert.Equal(video.Left + HudLayout.Edge, slot.Left, 3);
    }

    [Fact]
    public void MatchingAspect_FallsBackToOverlayInsideVideo()
    {
        var video = Video(1920, 1080, 1600, 900);
        var slot = HudLayout.PlaceStatusLine(video, 1600, 900, 1.0, 520, LineHeight);

        Assert.Equal(HudBarSide.Overlay, slot.Side);
        Assert.False(slot.Docked);
        Assert.Equal(video.Left + HudLayout.Edge, slot.Left, 3);
        Assert.Equal(video.Top + HudLayout.Edge, slot.Top, 3);
    }

    [Fact]
    public void NarrowSideBar_IsSkippedForTheNextCandidate()
    {
        // Left bar is only 120 px wide (below MinContentWidth + margins), so the top bar wins.
        var video = new ViewportRect(120, 72, 2080, 1170);
        var slot = HudLayout.PlaceStatusLine(video, 2304, 1440, 1.0, 520, LineHeight);

        Assert.Equal(HudBarSide.Top, slot.Side);
        Assert.True(slot.Bottom <= video.Top);
    }

    [Fact]
    public void Overlay_TruncatesWidthToTheVideo()
    {
        var video = Video(320, 180, 260, 146);
        var slot = HudLayout.PlaceStatusLine(video, 260, 146, 1.0, 900, 20);

        Assert.Equal(HudBarSide.Overlay, slot.Side);
        Assert.Equal(video.Width - HudLayout.Edge * 2, slot.Width, 3);
        Assert.True(slot.Left >= video.Left);
        Assert.True(slot.Right <= video.Right + 0.01);
    }

    [Fact]
    public void ChipCluster_PrefersTheRightBarAndHugsTheVideo()
    {
        var video = Video(1080, 2400, 2304, 1440);
        var slot = HudLayout.PlaceChipCluster(video, 2304, 1440, 1.0, 300, 22);

        Assert.Equal(HudBarSide.Right, slot.Side);
        Assert.Equal(video.Right + HudLayout.Edge, slot.Left, 3);
    }

    [Fact]
    public void HintStrip_PrefersTheBottomBar()
    {
        var video = Video(1920, 1080, 2304, 1440);
        var slot = HudLayout.PlaceHint(video, 2304, 1440, 1.0, 760, 22);

        Assert.Equal(HudBarSide.Bottom, slot.Side);
        Assert.Equal(video.Bottom + HudLayout.Edge, slot.Top, 3);
        Assert.True(slot.Top >= video.Bottom);
    }

    [Fact]
    public void HintStrip_DocksAtTheBottomOfASideBar()
    {
        var video = Video(1080, 2400, 2304, 1440); // no bottom bar, huge left bar
        var slot = HudLayout.PlaceHint(video, 2304, 1440, 1.0, 760, 24);

        Assert.Equal(HudBarSide.Left, slot.Side);
        Assert.True(slot.Top > video.Top + video.Height / 2);
        Assert.True(slot.Bottom <= video.Bottom);
    }

    [Fact]
    public void StatusLineAndHint_DoNotCollideInTheSameSideBar()
    {
        var video = Video(1080, 2400, 2304, 1440);
        var status = HudLayout.PlaceStatusLine(video, 2304, 1440, 1.0, 470, 24);
        var hint = HudLayout.PlaceHint(video, 2304, 1440, 1.0, 760, 24);

        Assert.Equal(HudBarSide.Left, status.Side);
        Assert.Equal(HudBarSide.Left, hint.Side);
        var overlap = status.Left < hint.Right &&
                      status.Right > hint.Left &&
                      status.Top < hint.Bottom &&
                      status.Bottom > hint.Top;
        Assert.False(overlap, $"status {status} overlaps hint {hint}");
    }

    [Fact]
    public void DockedSlotsNeverOverlapTheVideo()
    {
        var aspects = new (int Width, int Height)[]
        {
            (1080, 2400), (2400, 1080), (1920, 1080), (1080, 1920), (1600, 2560), (2560, 1600),
        };

        foreach (var (width, height) in aspects)
        {
            foreach (var (boxWidth, boxHeight) in new[] { (2304.0, 1440.0), (1920.0, 1080.0), (1280.0, 1024.0) })
            {
                var video = Video(width, height, boxWidth, boxHeight);
                foreach (var slot in new[]
                         {
                             HudLayout.PlaceStatusLine(video, boxWidth, boxHeight, 1.0, 520, LineHeight),
                             HudLayout.PlaceChipCluster(video, boxWidth, boxHeight, 1.0, 300, 22),
                             HudLayout.PlaceHint(video, boxWidth, boxHeight, 1.0, 760, 22),
                         })
                {
                    if (!slot.Docked)
                    {
                        continue;
                    }

                    var overlaps = slot.Left < video.Right - 0.01 &&
                                   slot.Right > video.Left + 0.01 &&
                                   slot.Top < video.Bottom - 0.01 &&
                                   slot.Bottom > video.Top + 0.01;
                    Assert.False(overlaps, $"docked {slot} overlaps video {video}");
                    Assert.True(slot.Left >= -0.01 && slot.Top >= -0.01);
                    Assert.True(slot.Right <= boxWidth + 0.01 && slot.Bottom <= boxHeight + 0.01);
                }
            }
        }
    }

    [Fact]
    public void Scale_GrowsEdgeAndMinimumWidth()
    {
        // A 250 DIP bar is usable at 100% DPI but too tight at 200% DPI (edge and minimum width
        // both double, so the element no longer fits and falls back to the video).
        var video = new ViewportRect(250, 0, 2054, 1440);
        var oneX = HudLayout.PlaceStatusLine(video, 2304, 1440, 1.0, 400, LineHeight);
        var twoX = HudLayout.PlaceStatusLine(video, 2304, 1440, 2.0, 400, 2 * LineHeight);

        Assert.Equal(HudBarSide.Left, oneX.Side);
        Assert.Equal(250 - HudLayout.Edge - 230, oneX.Left, 3);
        Assert.Equal(HudBarSide.Overlay, twoX.Side);
        Assert.Equal(video.Left + 2 * HudLayout.Edge, twoX.Left, 3);
        Assert.Equal(video.Top + 2 * HudLayout.Edge, twoX.Top, 3);
    }

    [Fact]
    public void EmptySurface_ReturnsUsableOverlaySlot()
    {
        var slot = HudLayout.PlaceStatusLine(new ViewportRect(0, 0, 0, 0), 0, 0, 1.0, 400, LineHeight);

        Assert.Equal(HudBarSide.Overlay, slot.Side);
        Assert.True(slot.Width >= 0);
        Assert.True(slot.Height >= 0);
    }
}
