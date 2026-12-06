namespace Joruvo.Input;

public enum MouseLookMode
{
    /// <summary>Clamp the virtual finger to the circle; camera stops at the edge.</summary>
    Clamp,

    /// <summary>When the edge is reached, lift and re-press at the center (continuous turn).</summary>
    Recenter,

    /// <summary>Let coordinates grow outside the screen, then recenter at a larger bound.</summary>
    Unbounded,
}

/// <summary>Tuning for mapping relative mouse movement to a touch-drag camera control.</summary>
public sealed class MouseLookOptions
{
    /// <summary>
    /// Minimum interval between two injected look batches. Raw input is event-driven, so this
    /// only throttles high-report-rate mice (for example 1000 Hz) to at most 250 touch MOVEs per
    /// second instead of queueing dozens of near-identical events per frame.
    /// </summary>
    public const int TargetFlushIntervalMs = 4;

    /// <summary>Pixels of virtual finger movement per raw mouse count.</summary>
    public double Sensitivity { get; set; } = 1.0;

    /// <summary>Anchor of the virtual finger, normalized to the video frame.</summary>
    public double CenterX { get; set; } = 0.50;

    public double CenterY { get; set; } = 0.5;

    /// <summary>Radius of the movement circle, normalized to the video frame.</summary>
    public double RadiusX { get; set; } = 0.20;

    public double RadiusY { get; set; } = 0.26;

    public bool InvertY { get; set; }

    public MouseLookMode Mode { get; set; } = MouseLookMode.Recenter;

    /// <summary>Pointer id used for the camera finger. 0 is the first touch and is the safest default.</summary>
    public int PointerId { get; set; } = 0;

    /// <summary>For <see cref="MouseLookMode.Unbounded"/>: recenter after this many radii.</summary>
    public double UnboundedFactor { get; set; } = 3.0;

    /// <summary>Minimum time between lift/re-press cycles.</summary>
    public int RecenterCooldownMs { get; set; } = 16;

    /// <summary>
    /// Split one flush into smaller MOVE steps (pixels). 0 disables sub-stepping (the default:
    /// look is flushed on every raw report / at up to 250 Hz, so one MOVE per batch is already
    /// smooth). Sub-stepping stays available for unusually slow flush cadences, but it multiplies
    /// the number of injected MotionEvents and can make fast flicks queue up behind a burst.
    /// </summary>
    public double StepPixels { get; set; }

    /// <summary>Keep this many pixels away from the real screen edge in Unbounded mode.</summary>
    public int EdgeMarginPixels { get; set; } = 4;

    /// <summary>
    /// Emit a short guard MOVE before an UP when the finger never moved, so Android does not
    /// treat DOWN+UP as a click. Hold-style pads (lookPad) disable this: they never want a
    /// release-time synthetic movement, especially one that could reach the screen edge.
    /// </summary>
    public bool GuardTap { get; set; } = true;

    public MouseLookOptions Clone() => (MouseLookOptions)MemberwiseClone();
}
