namespace Joruvo.Media;

/// <summary>Video decode/render preferences.</summary>
public sealed class VideoDecodeOptions
{
    /// <summary>Try D3D11VA hardware decoding first (falls back to software on failure).</summary>
    public bool PreferHardware { get; set; } = true;

    /// <summary>Optional FFmpeg shared-library directory; otherwise auto-detected.</summary>
    public string? FfmpegPath { get; set; }

    /// <summary>Enable low-delay decoder flags (no frame reordering, fast mode).</summary>
    public bool LowLatency { get; set; } = true;
}
