namespace Joruvo.Keymap;

/// <summary>
/// Conversions between the on-screen normalized coordinate space used by the editor/overlay and the
/// profile's declared canvas space (<c>normalized</c> or <c>absolute</c> pixels).
/// </summary>
public static class KeymapCanvasCoordinates
{
    /// <summary>True when the profile declares <c>canvas.mode=absolute</c> and a usable size.</summary>
    public static bool IsAbsolute(KeymapProfile profile, out int width, out int height)
    {
        width = 0;
        height = 0;
        var canvas = profile.Canvas;
        if (canvas is null ||
            !string.Equals(canvas.Mode?.Trim(), "absolute", StringComparison.OrdinalIgnoreCase) ||
            canvas.Width <= 0 ||
            canvas.Height <= 0)
        {
            return false;
        }

        width = canvas.Width;
        height = canvas.Height;
        return true;
    }

    /// <summary>Normalizes one profile point (absolute canvas → 0–1; normalized stays as-is).</summary>
    public static KeymapPoint ToNormalized(KeymapProfile profile, IReadOnlyList<double> point)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(point);
        if (point.Count < 2)
        {
            throw new ArgumentException("A point must contain at least two values.", nameof(point));
        }

        var x = point[0];
        var y = point[1];
        if (IsAbsolute(profile, out var width, out var height))
        {
            x /= width;
            y /= height;
        }

        return new KeymapPoint(Math.Clamp(x, 0, 1), Math.Clamp(y, 0, 1));
    }

    public static KeymapPoint? ToNormalized(KeymapProfile profile, double[]? point)
    {
        return point is { Length: >= 2 } ? ToNormalized(profile, (IReadOnlyList<double>)point) : null;
    }

    /// <summary>Converts an editor point back to the profile's canvas space.</summary>
    public static double[] ToProfile(KeymapProfile profile, KeymapPoint point)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var clamped = point.Clamp();
        if (IsAbsolute(profile, out var width, out var height))
        {
            return [Math.Round(clamped.X * width, 2), Math.Round(clamped.Y * height, 2)];
        }

        return [Math.Round(clamped.X, 4), Math.Round(clamped.Y, 4)];
    }

    /// <summary>
    /// Normalizes a joystick's circular radius to the shorter video/canvas side. A scalar becomes
    /// [r, r]; an array uses its first value.
    /// </summary>
    public static double? ToNormalizedRadius(KeymapProfile profile, double[]? radius)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (radius is not { Length: > 0 })
        {
            return null;
        }

        var value = radius[0];
        if (IsAbsolute(profile, out var width, out var height))
        {
            value /= Math.Min(width, height);
        }

        return Math.Clamp(value, 0, 0.45);
    }

    /// <summary>Writes a joystick circle radius back as [r, r] in the profile's canvas space.</summary>
    public static double[] ToProfileRadius(KeymapProfile profile, double normalized)
    {
        ArgumentNullException.ThrowIfNull(profile);
        normalized = Math.Clamp(normalized, 0, 0.45);
        if (IsAbsolute(profile, out var width, out var height))
        {
            var pixels = Math.Round(normalized * Math.Min(width, height), 2);
            return [pixels, pixels];
        }

        var value = Math.Round(normalized, 4);
        return [value, value];
    }

    /// <summary>Display size of the editor canvas: the declared absolute size or a 16:9 default.</summary>
    public static (int Width, int Height) DisplaySize(KeymapProfile profile, int fallbackWidth = 1280)
    {
        if (IsAbsolute(profile, out var width, out var height))
        {
            return (width, height);
        }

        fallbackWidth = Math.Clamp(fallbackWidth, 320, 3840);
        return (fallbackWidth, (int)Math.Round(fallbackWidth * 9.0 / 16.0));
    }
}
