namespace Joruvo.Media;

/// <summary>Shape of one keymap overlay marker drawn over the video.</summary>
public enum HudOverlayShape
{
    /// <summary>A button chip (rounded box + label).</summary>
    Button,

    /// <summary>A joystick reach circle (outline + centre chip).</summary>
    Ring,

    /// <summary>The mouse-look circle (dashed outline).</summary>
    Look,

    /// <summary>A swipe path from the marker to <see cref="HudOverlayItem.ToX"/>/<see cref="HudOverlayItem.ToY"/>.</summary>
    Path,
}

/// <summary>
/// One normalized keymap marker for the in-video HUD. Media owns this type so it does not need a
/// reference to <c>Joruvo.Keymap</c>; the App maps the compiled overlay to this record.
/// </summary>
public sealed record HudOverlayItem(
    double X,
    double Y,
    string Label,
    HudOverlayShape Shape,
    double RadiusX = 0,
    double RadiusY = 0,
    double ToX = double.NaN,
    double ToY = double.NaN,
    double Width = 0,
    double Height = 0,
    string? Caption = null,
    double Radius = 0)
{
    public bool HasTarget => double.IsFinite(ToX) && double.IsFinite(ToY);

    /// <summary>True when the profile declared an explicit button box.</summary>
    public bool HasBox => Width > 0 && Height > 0;

    /// <summary>True when this marker has a single circular radius (joystick).</summary>
    public bool HasCircle => Radius > 0;

    /// <summary>Short key-cap text drawn inside the marker circle (falls back to <see cref="Label"/>).</summary>
    public string KeyCaption => string.IsNullOrWhiteSpace(Caption) ? Label : Caption!;

    public HudOverlayItem Clamp()
    {
        return this with
        {
            X = Math.Clamp(X, 0, 1),
            Y = Math.Clamp(Y, 0, 1),
            RadiusX = Math.Clamp(RadiusX, 0, 0.45),
            RadiusY = Math.Clamp(RadiusY, 0, 0.45),
            Radius = Math.Clamp(Radius, 0, 0.45),
            Width = Math.Clamp(Width, 0, 1),
            Height = Math.Clamp(Height, 0, 1),
        };
    }
}
