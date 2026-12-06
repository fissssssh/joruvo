using Joruvo.Core.Media;

namespace Joruvo.Media;

/// <summary>Which part of the window a HUD element occupies.</summary>
public enum HudBarSide
{
    /// <summary>Directly on the video (no letterbox bar was big enough).</summary>
    Overlay,

    /// <summary>Letterbox bar left of the video.</summary>
    Left,

    /// <summary>Letterbox bar right of the video.</summary>
    Right,

    /// <summary>Letterbox bar above the video.</summary>
    Top,

    /// <summary>Letterbox bar below the video.</summary>
    Bottom,
}

/// <summary>
/// Placement of one HUD element in the same unit the caller uses (DIP for WPF, physical pixels
/// for the Direct2D HUD). <see cref="Width"/> is the space actually available, so a caller can
/// truncate its content to it instead of guessing.
/// </summary>
public readonly record struct HudSlot(HudBarSide Side, double Left, double Top, double Width, double Height)
{
    /// <summary>Right edge of the slot.</summary>
    public double Right => Left + Width;

    /// <summary>Bottom edge of the slot.</summary>
    public double Bottom => Top + Height;

    /// <summary>True when the element sits in a letterbox bar and therefore never covers the video.</summary>
    public bool Docked => Side != HudBarSide.Overlay;
}

/// <summary>
/// Places the mirror HUD around the video instead of on top of it. The mirror window is normally
/// sized to the video aspect (no bars), but fullscreen and transient resizes letterbox the picture:
/// those bars are the natural home of the telemetry line, the shortcut hint and the chips. When no
/// bar is usable the elements fall back to the edges of the video with a reduced footprint.
/// All math is pure so the Direct2D and WPF renderers share exactly the same decision.
/// </summary>
public static class HudLayout
{
    /// <summary>Gap between the video and a docked element, or between the surface edge and one.</summary>
    public const double Edge = 10;

    /// <summary>Below this width a docked element would show only a dot, so the next side is tried.</summary>
    public const double MinContentWidth = 200;

    private static readonly HudBarSide[] StatusOrder =
        [HudBarSide.Left, HudBarSide.Right, HudBarSide.Top, HudBarSide.Bottom];

    private static readonly HudBarSide[] ChipOrder =
        [HudBarSide.Right, HudBarSide.Left, HudBarSide.Top, HudBarSide.Bottom];

    private static readonly HudBarSide[] HintOrder =
        [HudBarSide.Bottom, HudBarSide.Left, HudBarSide.Right, HudBarSide.Top];

    private enum HudAnchor
    {
        TopLeft,
        TopRight,
        BottomLeft,
    }

    private enum HudVerticalAnchor
    {
        Top,
        Bottom,
    }

    /// <summary>
    /// Telemetry line: prefers a vertical bar (it stays next to the top of the picture), then the
    /// top bar, and only overlays the video when there is no bar at all.
    /// </summary>
    public static HudSlot PlaceStatusLine(
        ViewportRect video,
        double surfaceWidth,
        double surfaceHeight,
        double scale,
        double desiredWidth,
        double height) =>
        Place(
            video,
            surfaceWidth,
            surfaceHeight,
            scale,
            desiredWidth,
            height,
            StatusOrder,
            HudAnchor.TopLeft,
            HudVerticalAnchor.Top);

    /// <summary>Right-aligned chips (keymap loadout, help): prefers the right bar, then the top bar.</summary>
    public static HudSlot PlaceChipCluster(
        ViewportRect video,
        double surfaceWidth,
        double surfaceHeight,
        double scale,
        double desiredWidth,
        double height) =>
        Place(
            video,
            surfaceWidth,
            surfaceHeight,
            scale,
            desiredWidth,
            height,
            ChipOrder,
            HudAnchor.TopRight,
            HudVerticalAnchor.Top);

    /// <summary>
    /// One-line shortcut hint: prefers the bottom bar so the top edge stays quiet, and the bottom
    /// of a vertical bar so it never collides with the status line.
    /// </summary>
    public static HudSlot PlaceHint(
        ViewportRect video,
        double surfaceWidth,
        double surfaceHeight,
        double scale,
        double desiredWidth,
        double height) =>
        Place(
            video,
            surfaceWidth,
            surfaceHeight,
            scale,
            desiredWidth,
            height,
            HintOrder,
            HudAnchor.BottomLeft,
            HudVerticalAnchor.Bottom);

    private static HudSlot Place(
        ViewportRect video,
        double surfaceWidth,
        double surfaceHeight,
        double scale,
        double desiredWidth,
        double height,
        HudBarSide[] order,
        HudAnchor anchor,
        HudVerticalAnchor verticalAnchor)
    {
        if (double.IsNaN(scale) || double.IsInfinity(scale) || scale <= 0)
        {
            scale = 1;
        }

        var edge = Edge * scale;
        var minWidth = MinContentWidth * scale;
        var wanted = Math.Max(0, desiredWidth);
        if (double.IsNaN(wanted) || double.IsInfinity(wanted))
        {
            wanted = 0;
        }

        height = double.IsNaN(height) || double.IsInfinity(height)
            ? 0
            : Math.Clamp(height, 0, double.MaxValue);

        if (surfaceWidth <= 0 || surfaceHeight <= 0 || video.IsEmpty ||
            double.IsNaN(surfaceWidth) || double.IsNaN(surfaceHeight))
        {
            var fallbackWidth = double.IsNaN(surfaceWidth) ? 0 : Math.Min(wanted, surfaceWidth);
            return new HudSlot(HudBarSide.Overlay, edge, edge, Math.Max(0, fallbackWidth), height);
        }

        foreach (var side in order)
        {
            var slot = TryBar(video, surfaceWidth, surfaceHeight, edge, minWidth, wanted, height, side, verticalAnchor);
            if (slot is { } docked)
            {
                return docked;
            }
        }

        var available = Math.Max(0, video.Width - edge * 2);
        var width = Math.Min(wanted, available);
        var left = anchor == HudAnchor.TopRight ? video.Right - edge - width : video.Left + edge;
        var top = anchor == HudAnchor.BottomLeft ? video.Bottom - edge - height : video.Top + edge;
        return new HudSlot(
            HudBarSide.Overlay,
            Clamp(left, edge, surfaceWidth - edge - width),
            Clamp(top, edge, surfaceHeight - edge - height),
            width,
            height);
    }

    private static HudSlot? TryBar(
        ViewportRect video,
        double surfaceWidth,
        double surfaceHeight,
        double edge,
        double minWidth,
        double wanted,
        double height,
        HudBarSide side,
        HudVerticalAnchor verticalAnchor)
    {
        switch (side)
        {
            case HudBarSide.Left:
            {
                var available = video.Left - edge * 2;
                if (available < minWidth || surfaceHeight < height + edge * 2)
                {
                    return null;
                }

                var width = Math.Min(wanted, available);
                return new HudSlot(
                    side,
                    video.Left - edge - width,
                    SideBarTop(video, surfaceHeight, edge, height, verticalAnchor),
                    width,
                    height);
            }

            case HudBarSide.Right:
            {
                var available = surfaceWidth - video.Right - edge * 2;
                if (available < minWidth || surfaceHeight < height + edge * 2)
                {
                    return null;
                }

                var width = Math.Min(wanted, available);
                return new HudSlot(
                    side,
                    video.Right + edge,
                    SideBarTop(video, surfaceHeight, edge, height, verticalAnchor),
                    width,
                    height);
            }

            case HudBarSide.Top:
            {
                var available = video.Width - edge * 2;
                if (available < minWidth || video.Top < height + edge * 2)
                {
                    return null;
                }

                var width = Math.Min(wanted, available);
                return new HudSlot(side, video.Left + edge, video.Top - edge - height, width, height);
            }

            case HudBarSide.Bottom:
            {
                var available = video.Width - edge * 2;
                if (available < minWidth || surfaceHeight - video.Bottom < height + edge * 2)
                {
                    return null;
                }

                var width = Math.Min(wanted, available);
                return new HudSlot(side, video.Left + edge, video.Bottom + edge, width, height);
            }

            default:
                return null;
        }
    }

    private static double SideBarTop(
        ViewportRect video,
        double surfaceHeight,
        double edge,
        double height,
        HudVerticalAnchor anchor)
    {
        var top = anchor == HudVerticalAnchor.Bottom
            ? video.Bottom - edge - height
            : video.Top + edge;
        return ClampTop(top, height, surfaceHeight, edge);
    }

    private static double ClampTop(double top, double height, double surfaceHeight, double edge) =>
        Clamp(top, edge, surfaceHeight - edge - height);

    private static double Clamp(double value, double min, double max) =>
        max < min ? min : Math.Clamp(value, min, max);
}
