namespace Joruvo.Input;

/// <summary>A mapped touch coordinate plus whether the pointer was inside the video rectangle.</summary>
public readonly record struct PointerMapResult(int X, int Y, bool Inside);

/// <summary>
/// Maps a point in the video surface (physical pixels, letterboxed when the surface aspect differs
/// from the frame) to a device frame coordinate. This is the inverse of the rectangle computed by
/// <see cref="Core.Media.VideoViewport.FitInside"/> for both presenters.
/// </summary>
public static class PointerMapper
{
    public static PointerMapResult Map(
        double x,
        double y,
        int frameWidth,
        int frameHeight,
        double surfaceWidth,
        double surfaceHeight)
    {
        if (frameWidth <= 0 || frameHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(frameWidth), "The video frame size must be positive.");
        }

        if (surfaceWidth <= 0 || surfaceHeight <= 0 ||
            double.IsNaN(surfaceWidth) || double.IsNaN(surfaceHeight))
        {
            return new PointerMapResult(0, 0, false);
        }

        var scale = Math.Min(surfaceWidth / frameWidth, surfaceHeight / frameHeight);
        var shownWidth = frameWidth * scale;
        var shownHeight = frameHeight * scale;
        var left = (surfaceWidth - shownWidth) / 2;
        var top = (surfaceHeight - shownHeight) / 2;

        var inside = x >= left && x < left + shownWidth && y >= top && y < top + shownHeight;
        var px = (x - left) / scale;
        var py = (y - top) / scale;

        var mappedX = (int)Math.Clamp(Math.Floor(px), 0, frameWidth - 1);
        var mappedY = (int)Math.Clamp(Math.Floor(py), 0, frameHeight - 1);
        return new PointerMapResult(mappedX, mappedY, inside);
    }
}
