namespace Joruvo.Core.Media;

/// <summary>Client-area size (device-independent pixels) of a video viewport.</summary>
public readonly record struct ViewportSize(double Width, double Height);

/// <summary>Position and size of the video rectangle inside a larger surface (letterboxing).</summary>
public readonly record struct ViewportRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;

    public double Bottom => Top + Height;

    public bool IsEmpty => Width <= 0 || Height <= 0;
}

/// <summary>
/// Aspect-preserving window math shared by the mirror window and its tests. The preferred size
/// displays one video pixel per physical screen pixel (accounting for DPI), capped to a box.
/// </summary>
public static class VideoViewport
{
    /// <summary>
    /// Computes the largest client size that shows the whole video without letterboxing.
    /// Unless <paramref name="allowUpscale"/> is true, videos smaller than the box keep their
    /// 1:1 pixel size, so the window opens at native size when it fits.
    /// </summary>
    public static ViewportSize FitToBox(
        int videoWidth,
        int videoHeight,
        double dpiScaleX,
        double dpiScaleY,
        double maxWidth,
        double maxHeight,
        bool allowUpscale = false)
    {
        if (videoWidth <= 0 || videoHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(videoWidth), "Video size must be positive.");
        }

        if (dpiScaleX <= 0 || dpiScaleY <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(dpiScaleX), "DPI scale must be positive.");
        }

        if (maxWidth <= 0 || maxHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxWidth), "The available box must be positive.");
        }

        // One video pixel per physical pixel: DIP size = pixels / DPI scale.
        var nativeWidth = videoWidth / dpiScaleX;
        var nativeHeight = videoHeight / dpiScaleY;

        var fit = Math.Min(maxWidth / nativeWidth, maxHeight / nativeHeight);
        var scale = allowUpscale ? fit : Math.Min(1.0, fit);
        return new ViewportSize(nativeWidth * scale, nativeHeight * scale);
    }

    /// <summary>Client height that keeps <paramref name="aspect"/> for a given client width.</summary>
    public static double HeightForWidth(double width, double aspect)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width));
        }

        if (aspect <= 0 || double.IsNaN(aspect) || double.IsInfinity(aspect))
        {
            throw new ArgumentOutOfRangeException(nameof(aspect));
        }

        return width / aspect;
    }

    /// <summary>Client width that keeps <paramref name="aspect"/> for a given client height.</summary>
    public static double WidthForHeight(double height, double aspect)
    {
        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height));
        }

        if (aspect <= 0 || double.IsNaN(aspect) || double.IsInfinity(aspect))
        {
            throw new ArgumentOutOfRangeException(nameof(aspect));
        }

        return height * aspect;
    }

    /// <summary>
    /// Places a <paramref name="contentWidth"/> × <paramref name="contentHeight"/> picture inside a
    /// box of <paramref name="boxWidth"/> × <paramref name="boxHeight"/>, preserving its aspect ratio
    /// and centering it (letterboxing). Used by the swap-chain presenter, which owns the whole
    /// window client area instead of sizing the window to the video.
    /// </summary>
    public static ViewportRect FitInside(
        int contentWidth,
        int contentHeight,
        double boxWidth,
        double boxHeight,
        bool allowUpscale = true)
    {
        if (contentWidth <= 0 || contentHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(contentWidth), "Video size must be positive.");
        }

        if (boxWidth <= 0 || boxHeight <= 0 ||
            double.IsNaN(boxWidth) || double.IsNaN(boxHeight) ||
            double.IsInfinity(boxWidth) || double.IsInfinity(boxHeight))
        {
            throw new ArgumentOutOfRangeException(nameof(boxWidth), "The box must be a positive finite size.");
        }

        var scale = Math.Min(boxWidth / contentWidth, boxHeight / contentHeight);
        if (!allowUpscale)
        {
            scale = Math.Min(1.0, scale);
        }

        var width = contentWidth * scale;
        var height = contentHeight * scale;
        return new ViewportRect((boxWidth - width) / 2, (boxHeight - height) / 2, width, height);
    }
}
