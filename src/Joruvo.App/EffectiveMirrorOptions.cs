using Joruvo.Core.Session;

namespace Joruvo.App;

/// <summary>How a settings change can reach an already running mirror session.</summary>
public enum SettingsApplyPlan
{
    /// <summary>Nothing the running session can change (e.g. only the startup-fullscreen flag).</summary>
    None,

    /// <summary>Local audio playback (volume/mute/buffer) and/or HUD visibility: apply immediately.</summary>
    Live,

    /// <summary>Stream or decoder options changed: reconnect the device session with the new options.</summary>
    Reconnect,

    /// <summary>Renderer/vsync changed: needs a new mirror window (presenter cannot be swapped live).</summary>
    NewWindow,
}

/// <summary>
/// One mirror session's effective settings: persisted settings with explicit command-line
/// overrides applied. Built once per window/session.
/// </summary>
public sealed record EffectiveMirrorOptions(
    int MaxSize,
    double MaxFps,
    int VideoBitRate,
    string VideoCodec,
    bool Audio,
    string AudioCodec,
    string AudioSource,
    int AudioBitRate,
    int AudioBufferMs,
    int VolumePercent,
    bool Muted,
    bool StayAwake,
    bool PowerOn,
    bool ClipboardAutosync,
    bool ShowTouches,
    bool Control,
    string TouchInjection,
    bool TunnelForward,
    bool SoftwareDecode,
    string Renderer,
    bool StartFullscreen,
    bool ShowHud,
    bool VSync,
    bool KeymapEnabled,
    bool KeymapAutoSwitch,
    string? KeymapDirectory,
    string? KeymapProfile,
    bool ShowKeymapHud,
    bool ShowKeymapOverlay)
{
    public static EffectiveMirrorOptions Resolve(AppOptions options, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(settings);

        var mirror = settings.Mirror;
        var merged = mirror.Clone();

        merged.MaxSize = options.MaxSize ?? mirror.MaxSize;
        merged.MaxFps = options.MaxFps ?? mirror.MaxFps;
        merged.VideoBitRate = options.Bitrate ?? mirror.VideoBitRate;
        merged.VideoCodec = options.VideoCodec ?? mirror.VideoCodec;
        merged.Audio = options.Audio ?? mirror.Audio;
        merged.AudioCodec = options.AudioCodec ?? mirror.AudioCodec;
        merged.AudioSource = options.AudioSource ?? mirror.AudioSource;
        merged.AudioBitRate = options.AudioBitRate ?? mirror.AudioBitRate;
        merged.VolumePercent = options.Volume ?? mirror.VolumePercent;
        merged.Muted = options.Muted ?? mirror.Muted;
        merged.AudioBufferMs = options.AudioBufferMs ?? mirror.AudioBufferMs;        merged.TunnelForward = options.Forward ?? mirror.TunnelForward;
        merged.SoftwareDecode = options.Software ?? mirror.SoftwareDecode;
        merged.Renderer = options.Renderer ?? mirror.Renderer;
        merged.ShowHud = options.Hud ?? mirror.ShowHud;
        merged.VSync = options.VSync ?? mirror.VSync;
        merged.Control = options.Control ?? mirror.Control;
        merged.TouchInjection = options.TouchInjection ?? mirror.TouchInjection;
        merged.KeymapEnabled = options.Keymap ?? mirror.KeymapEnabled;
        merged.KeymapAutoSwitch = options.KeymapAutoSwitch ?? mirror.KeymapAutoSwitch;
        merged.KeymapDirectory = options.KeymapDirectory ?? mirror.KeymapDirectory;
        merged.KeymapProfile = options.KeymapProfile ?? mirror.KeymapProfile;
        merged.ShowKeymapHud = mirror.ShowKeymapHud;
        merged.ShowKeymapOverlay = options.KeymapOverlay ?? mirror.ShowKeymapOverlay;

        // Fullscreen is opt-in: a device session follows the saved preference (default off), and
        // offline playback also stays windowed unless --fullscreen is passed explicitly.
        merged.StartFullscreen = options.Fullscreen ??
            (options.File is not null ? false : mirror.StartFullscreen);
        merged.Normalize();

        return new EffectiveMirrorOptions(
            MaxSize: merged.MaxSize,
            MaxFps: merged.MaxFps,
            VideoBitRate: merged.VideoBitRate,
            VideoCodec: merged.VideoCodec,
            Audio: merged.Audio,
            AudioCodec: merged.AudioCodec,
            AudioSource: merged.AudioSource,
            AudioBitRate: merged.AudioBitRate,
            AudioBufferMs: merged.AudioBufferMs,
            VolumePercent: merged.VolumePercent,
            Muted: merged.Muted,
            StayAwake: merged.StayAwake,
            PowerOn: merged.PowerOn,
            ClipboardAutosync: merged.ClipboardAutosync,
            ShowTouches: merged.ShowTouches,
            Control: merged.Control,
            TouchInjection: merged.TouchInjection,
            TunnelForward: merged.TunnelForward,
            SoftwareDecode: merged.SoftwareDecode,
            Renderer: merged.Renderer,
            StartFullscreen: merged.StartFullscreen,
            ShowHud: merged.ShowHud,
            VSync: merged.VSync,
            KeymapEnabled: merged.KeymapEnabled,
            KeymapAutoSwitch: merged.KeymapAutoSwitch,
            KeymapDirectory: merged.KeymapDirectory,
            KeymapProfile: merged.KeymapProfile,
            ShowKeymapHud: merged.ShowKeymapHud,
            ShowKeymapOverlay: merged.ShowKeymapOverlay);
    }

    /// <summary>True when both sessions would start scrcpy-server with the same stream options.</summary>
    public bool HasSameStreamOptions(EffectiveMirrorOptions other)
    {
        return MaxSize == other.MaxSize &&
               MaxFps.Equals(other.MaxFps) &&
               VideoBitRate == other.VideoBitRate &&
               string.Equals(VideoCodec, other.VideoCodec, StringComparison.OrdinalIgnoreCase) &&
               Audio == other.Audio &&
               string.Equals(AudioCodec, other.AudioCodec, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(AudioSource, other.AudioSource, StringComparison.OrdinalIgnoreCase) &&
               AudioBitRate == other.AudioBitRate &&
               StayAwake == other.StayAwake &&
               PowerOn == other.PowerOn &&
               ClipboardAutosync == other.ClipboardAutosync &&
               ShowTouches == other.ShowTouches &&
               Control == other.Control &&
               TunnelForward == other.TunnelForward &&
               SoftwareDecode == other.SoftwareDecode;
    }

    /// <summary>True when only local audio playback settings differ.</summary>
    public bool HasSameAudioPlayback(EffectiveMirrorOptions other)
    {
        return AudioBufferMs == other.AudioBufferMs &&
               VolumePercent == other.VolumePercent &&
               Muted == other.Muted;
    }

    /// <summary>
    /// True when the local (no reconnect) input behavior is unchanged. TouchInjection is excluded
    /// on purpose: switching the injection path takes effect on the next mirror session, so it must
    /// not request a live update or a reconnect.
    /// </summary>
    public bool HasSameInputOptions(EffectiveMirrorOptions other)
    {
        return KeymapEnabled == other.KeymapEnabled &&
               KeymapAutoSwitch == other.KeymapAutoSwitch &&
               ShowKeymapHud == other.ShowKeymapHud &&
               ShowKeymapOverlay == other.ShowKeymapOverlay &&
               string.Equals(KeymapDirectory ?? string.Empty, other.KeymapDirectory ?? string.Empty, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(KeymapProfile ?? string.Empty, other.KeymapProfile ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Decides how a settings change can be applied to the running session.</summary>
    public static SettingsApplyPlan PlanFor(EffectiveMirrorOptions current, EffectiveMirrorOptions updated)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(updated);

        if (!current.HasSameStreamOptions(updated))
        {
            return SettingsApplyPlan.Reconnect;
        }

        if (!string.Equals(current.Renderer, updated.Renderer, StringComparison.OrdinalIgnoreCase) ||
            current.VSync != updated.VSync)
        {
            return SettingsApplyPlan.NewWindow;
        }

        if (!current.HasSameAudioPlayback(updated) ||
            !current.HasSameInputOptions(updated) ||
            current.ShowHud != updated.ShowHud)
        {
            return SettingsApplyPlan.Live;
        }

        // Only startup-only flags changed (e.g. StartFullscreen, TouchInjection). TouchInjection is
        // intentionally absent from the stream and input comparisons: the injection path is fixed
        // when a mirror session starts, so a change applies to the next session without reconnecting.
        return SettingsApplyPlan.None;
    }

    /// <summary>Copies these values into a server-options object.</summary>
    public ScrcpyServerOptions CreateServerOptions(string? adbPath, string? serverJarPath)
    {
        return new ScrcpyServerOptions
        {
            AdbPath = adbPath,
            ServerJarPath = serverJarPath,
            TunnelForward = TunnelForward,
            Video = true,
            Audio = Audio,
            Control = Control,
            StayAwake = StayAwake,
            PowerOn = PowerOn,
            ClipboardAutosync = ClipboardAutosync,
            ShowTouches = ShowTouches,
            MaxSize = MaxSize,
            VideoBitRate = VideoBitRate,
            MaxFps = MaxFps,
            VideoCodec = VideoCodec,
            AudioCodec = AudioCodec,
            AudioSource = AudioSource,
            AudioBitRate = AudioBitRate,
        };
    }
}
