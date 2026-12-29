namespace Joruvo.Media;

/// <summary>Visual importance of an individual HUD metric.</summary>
public enum HudMetricTone
{
    Neutral,
    Accent,
    Live,
    Warning,
    Danger,
}

/// <summary>One labelled telemetry value in the mirror HUD (for example "FPS" / "59.8").</summary>
public sealed record HudMetric(string Label, string Value, HudMetricTone Tone = HudMetricTone.Neutral);

/// <summary>
/// Immutable HUD content for <see cref="SwapChainVideoPresenter"/>. The UI thread builds a new
/// snapshot a few times per second; the media thread only reads the latest one, so HUD updates
/// never block decoding and a slow HUD cannot queue up work.
/// </summary>
/// <param name="Title">Source label (device name or recording file) shown next to the live state.</param>
/// <param name="Notice">Optional transient message (toast) shown under the status line.</param>
/// <param name="Hint">One-line help text drawn at the edge of the surface (may be null).</param>
/// <param name="Visible">false hides the HUD without stopping presentation.</param>
/// <param name="DpiScale">Window DPI scale, so the HUD keeps its physical size.</param>
/// <param name="Overlay">Optional keymap markers drawn over the video (M6).</param>
/// <param name="Metrics">Optional telemetry chips shown in the status line.</param>
/// <param name="Mode">Optional loadout label (active keymap / input state) shown as a top chip.</param>
public sealed record HudSnapshot(
    string Title,
    string? Notice,
    string? Hint,
    bool Visible,
    double DpiScale,
    IReadOnlyList<HudOverlayItem>? Overlay = null,
    IReadOnlyList<HudMetric>? Metrics = null,
    string? Mode = null,
    float OverlayOpacity = 1f)
{
    public static HudSnapshot Hidden { get; } = new(string.Empty, null, null, false, 1.0);
}
