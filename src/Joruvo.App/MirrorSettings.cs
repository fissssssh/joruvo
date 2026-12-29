using System.Globalization;

namespace Joruvo.App;

/// <summary>
/// scrcpy/player options persisted in <c>settings.json</c>. They are applied when the next mirror
/// session starts; changing them does not affect an already running session.
/// </summary>
public sealed class MirrorSettings
{
    public const int DefaultMaxSize = 1920;
    public const double DefaultMaxFps = 60;
    public const int DefaultVideoBitRate = 8_000_000;
    public const string DefaultVideoCodec = "h264";
    public const string DefaultAudioCodec = "opus";
    public const string DefaultAudioSource = "output";
    public const int DefaultAudioBitRate = 128_000;
    public const int DefaultAudioBufferMs = 100;
    public const string DefaultRenderer = "swapchain";
    public const string DefaultTouchInjection = "sdk";

    public static readonly string[] VideoCodecs = ["h264", "h265", "av1"];

    public static readonly string[] AudioCodecs = ["opus", "aac", "flac"];

    public static readonly string[] AudioSources = ["output", "mic"];

    /// <summary>Video presentation path: swap chain (fullscreen) or D3DImage (window fallback).</summary>
    public static readonly string[] Renderers = ["swapchain", "d3dimage"];

    /// <summary>Touch injection path: scrcpy SDK events (default) or a UHID virtual touchscreen.</summary>
    public static readonly string[] TouchInjections = ["sdk", "uhid"];

    /// <summary>Longest side in pixels; 0 keeps the device resolution.</summary>
    public int MaxSize { get; set; } = DefaultMaxSize;

    public double MaxFps { get; set; } = DefaultMaxFps;

    public int VideoBitRate { get; set; } = DefaultVideoBitRate;

    public string VideoCodec { get; set; } = DefaultVideoCodec;

    /// <summary>Forward and play device audio (Android 11+); enabled by default since M3.</summary>
    public bool Audio { get; set; } = true;

    public string AudioCodec { get; set; } = DefaultAudioCodec;

    public string AudioSource { get; set; } = DefaultAudioSource;

    public int AudioBitRate { get; set; } = DefaultAudioBitRate;

    /// <summary>
    /// Target decoded-audio queue in milliseconds (40–500). Larger values absorb Wi-Fi jitter but
    /// add latency; it can be changed while mirroring without reconnecting.
    /// </summary>
    public int AudioBufferMs { get; set; } = DefaultAudioBufferMs;

    /// <summary>Local playback volume 0–100 (does not affect the device). Applied live.</summary>
    public int VolumePercent { get; set; } = 100;

    /// <summary>Mute local playback while keeping the buffer filled. Applied live.</summary>
    public bool Muted { get; set; }

    public bool StayAwake { get; set; } = true;

    public bool PowerOn { get; set; } = true;

    public bool ClipboardAutosync { get; set; } = true;

    public bool ShowTouches { get; set; }

    /// <summary>Open the scrcpy control socket and inject keyboard/mouse input (M4).</summary>
    public bool Control { get; set; } = true;

    /// <summary>
    /// Touch injection path: <c>sdk</c> sends INJECT_TOUCH_EVENT (default), <c>uhid</c> uses a
    /// virtual touchscreen. Applied when the next mirror session starts.
    /// </summary>
    public string TouchInjection { get; set; } = DefaultTouchInjection;

    /// <summary>false = adb reverse (default), true = adb forward.</summary>
    public bool TunnelForward { get; set; }

    /// <summary>Force FFmpeg software decoding instead of D3D11VA.</summary>
    public bool SoftwareDecode { get; set; }

    /// <summary>Presentation path for the next session: <c>swapchain</c> or <c>d3dimage</c>.</summary>
    public string Renderer { get; set; } = DefaultRenderer;

    /// <summary>Enter borderless fullscreen when the mirror window opens (opt-in presentation).</summary>
    public bool StartFullscreen { get; set; }

    /// <summary>Draw the in-video stats HUD (D3D HUD in swap-chain mode, WPF panel otherwise).</summary>
    public bool ShowHud { get; set; } = true;

    /// <summary>
    /// Present with vsync. Disabling it allows tearing for the lowest input latency when the
    /// system supports <c>DXGI_FEATURE_PRESENT_ALLOW_TEARING</c>.
    /// </summary>
    public bool VSync { get; set; } = true;

    /// <summary>Enable the M5 keymap layer (profiles are still selected by foreground app).</summary>
    public bool KeymapEnabled { get; set; } = true;

    /// <summary>Poll the foreground package every 2 s and switch to the matching profile (advanced).</summary>
    public bool KeymapAutoSwitch { get; set; }

    /// <summary>Profile directory; null uses <see cref="AppPaths.KeymapsDirectory"/>.</summary>
    public string? KeymapDirectory { get; set; }

    /// <summary>Preferred profile name or file applied at startup (before auto-switch runs).</summary>
    public string? KeymapProfile { get; set; }

    /// <summary>Add the active profile/pointer line to the HUD.</summary>
    public bool ShowKeymapHud { get; set; } = true;

    /// <summary>
    /// Draw the active profile's mapping buttons on top of the video. M6.2 shows them by default
    /// (resized buttons, joystick rings, look circle and swipe paths).
    /// </summary>
    public bool ShowKeymapOverlay { get; set; } = true;

    public int KeymapTransparencyPercent { get; set; } = 30;

    internal double KeymapOpacity => 1 - KeymapTransparencyPercent / 100d;

    public MirrorSettings Clone()
    {
        return new MirrorSettings
        {
            MaxSize = MaxSize,
            MaxFps = MaxFps,
            VideoBitRate = VideoBitRate,
            VideoCodec = VideoCodec,
            Audio = Audio,
            AudioCodec = AudioCodec,
            AudioSource = AudioSource,
            AudioBitRate = AudioBitRate,
            AudioBufferMs = AudioBufferMs,
            VolumePercent = VolumePercent,
            Muted = Muted,
            StayAwake = StayAwake,
            PowerOn = PowerOn,
            ClipboardAutosync = ClipboardAutosync,
            ShowTouches = ShowTouches,
            Control = Control,
            TouchInjection = TouchInjection,
            TunnelForward = TunnelForward,
            SoftwareDecode = SoftwareDecode,
            Renderer = Renderer,
            StartFullscreen = StartFullscreen,
            ShowHud = ShowHud,
            VSync = VSync,
            KeymapEnabled = KeymapEnabled,
            KeymapAutoSwitch = KeymapAutoSwitch,
            KeymapDirectory = KeymapDirectory,
            KeymapProfile = KeymapProfile,
            ShowKeymapHud = ShowKeymapHud,
            ShowKeymapOverlay = ShowKeymapOverlay,
            KeymapTransparencyPercent = KeymapTransparencyPercent,
        };
    }

    /// <summary>Clamps hand-edited JSON to values the server and UI understand.</summary>
    public void Normalize()
    {
        MaxSize = MaxSize switch
        {
            <= 0 => 0,
            < 240 => 240,
            > 7680 => 7680,
            _ => MaxSize,
        };

        if (double.IsNaN(MaxFps) || MaxFps < 0)
        {
            MaxFps = DefaultMaxFps;
        }
        else if (MaxFps > 240)
        {
            MaxFps = 240;
        }

        VideoBitRate = Math.Clamp(VideoBitRate, 100_000, 100_000_000);
        VideoCodec = NormalizeChoice(VideoCodec, VideoCodecs, DefaultVideoCodec);
        AudioCodec = NormalizeChoice(AudioCodec, AudioCodecs, DefaultAudioCodec);
        AudioSource = NormalizeChoice(AudioSource, AudioSources, DefaultAudioSource);
        AudioBitRate = Math.Clamp(AudioBitRate, 16_000, 512_000);
        AudioBufferMs = Math.Clamp(AudioBufferMs, 40, 500);
        KeymapTransparencyPercent = Math.Clamp(KeymapTransparencyPercent, 0, 100);
        VolumePercent = Math.Clamp(VolumePercent, 0, 100);
        Renderer = NormalizeChoice(Renderer, Renderers, DefaultRenderer);
        TouchInjection = NormalizeChoice(TouchInjection, TouchInjections, DefaultTouchInjection);
        KeymapDirectory = string.IsNullOrWhiteSpace(KeymapDirectory) ? null : KeymapDirectory.Trim();
        KeymapProfile = string.IsNullOrWhiteSpace(KeymapProfile) ? null : KeymapProfile.Trim();
    }

    /// <summary>Human readable summary used in the device manager and logs.</summary>
    public string Describe()
    {
        var resolution = MaxSize == 0 ? "原始分辨率" : $"最长边 {MaxSize}";
        var fps = MaxFps > 0 ? MaxFps.ToString("0.###", CultureInfo.InvariantCulture) + " fps" : "帧率不限";
        var bitrate = VideoBitRate >= 1_000_000
            ? (VideoBitRate / 1_000_000.0).ToString("0.#", CultureInfo.InvariantCulture) + " Mbps"
            : (VideoBitRate / 1000.0).ToString("0", CultureInfo.InvariantCulture) + " kbps";
        var codec = VideoCodec switch
        {
            "h264" => "H.264",
            "h265" => "H.265",
            "av1" => "AV1",
            _ => VideoCodec.ToUpperInvariant(),
        };
        var audio = Audio ? $"音频 {AudioCodec}" : "音频关";
        return $"{resolution} · {fps} · {bitrate} · {codec} · {audio}";
    }

    private static string NormalizeChoice(string? value, string[] allowed, string fallback)
    {
        var normalized = value?.Trim().ToLowerInvariant();
        return normalized is not null && Array.IndexOf(allowed, normalized) >= 0 ? normalized : fallback;
    }
}
