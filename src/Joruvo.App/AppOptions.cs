using System.Globalization;

namespace Joruvo.App;

/// <summary>
/// Parsed command line. Options that can also come from the settings page are nullable so the
/// command line only overrides what it explicitly sets. A direct playback/mirror request bypasses
/// the device manager.
/// </summary>
public sealed class AppOptions
{
    public string? File { get; private init; }

    public string? Serial { get; private init; }

    public string? AdbPath { get; private init; }

    public string? ServerPath { get; private init; }

    public string? RecordPath { get; private init; }

    public string? SnapshotPath { get; private init; }

    public int SnapshotDelayMs { get; private init; } = 2000;

    public double ExitAfterSeconds { get; private init; }

    /// <summary>null = use the settings page value.</summary>
    public bool? Software { get; private init; }

    public bool NoPace { get; private init; }

    /// <summary>null = use the settings page value; true forces adb forward.</summary>
    public bool? Forward { get; private init; }

    public int? MaxSize { get; private init; }

    public int? Bitrate { get; private init; }

    public double? MaxFps { get; private init; }

    public string? VideoCodec { get; private init; }

    /// <summary>null = use the settings page value; true/false force audio forwarding.</summary>
    public bool? Audio { get; private init; }

    public string? AudioCodec { get; private init; }

    public string? AudioSource { get; private init; }

    public int? AudioBitRate { get; private init; }

    /// <summary>null = use the settings page value; local playback volume 0–100.</summary>
    public int? Volume { get; private init; }

    /// <summary>null = use the settings page value; mute local playback.</summary>
    public bool? Muted { get; private init; }

    /// <summary>null = use the settings page value; local audio buffer target in milliseconds.</summary>
    public int? AudioBufferMs { get; private init; }

    public string? LogPath { get; private init; }

    public string? FfmpegPath { get; private init; }

    /// <summary>Skip the automatic adb/FFmpeg/scrcpy-server download during startup.</summary>
    public bool NoDependencyDownload { get; private init; }

    /// <summary>Skip all update checks, including the manual button in the settings page.</summary>
    public bool NoUpdateCheck { get; private init; }

    /// <summary>null = use the settings page value; "swapchain" or "d3dimage".</summary>
    public string? Renderer { get; private init; }

    /// <summary>null = use the settings page value; true forces borderless fullscreen.</summary>
    public bool? Fullscreen { get; private init; }

    /// <summary>null = use the settings page value; true/false force the stats HUD.</summary>
    public bool? Hud { get; private init; }

    /// <summary>null = use the settings page value; false allows tearing for lower latency.</summary>
    public bool? VSync { get; private init; }

    /// <summary>null = use the settings page value; open the scrcpy control socket.</summary>
    public bool? Control { get; private init; }

    /// <summary>
    /// null = use the settings page value; <c>sdk</c> sends INJECT_TOUCH_EVENT, <c>uhid</c> uses a
    /// virtual touchscreen. Unknown values are treated as not specified.
    /// </summary>
    public string? TouchInjection { get; private init; }

    /// <summary>null = use the settings page value; enable the keymap layer.</summary>
    public bool? Keymap { get; private init; }

    /// <summary>null = use the settings page value; switch profiles with the foreground app.</summary>
    public bool? KeymapAutoSwitch { get; private init; }

    /// <summary>Profile directory override; null uses the settings page / per-user directory.</summary>
    public string? KeymapDirectory { get; private init; }

    /// <summary>Profile name or file to load before auto-switch runs.</summary>
    public string? KeymapProfile { get; private init; }

    /// <summary>null = use the settings page value; draw keymap points over the video.</summary>
    public bool? KeymapOverlay { get; private init; }

    /// <summary>
    /// True when the command line asks for a specific mirror/playback run (automation, recording,
    /// snapshot or an explicit serial) and should not wait for the device manager.
    /// </summary>
    public bool IsDirectMirror =>
        File is not null ||
        Serial is not null ||
        RecordPath is not null ||
        SnapshotPath is not null ||
        ExitAfterSeconds > 0;

    public static AppOptions Parse() => Parse(Environment.GetCommandLineArgs());

    /// <summary>Parses an explicit argument vector (used by tests and tooling).</summary>
    public static AppOptions Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        return new AppOptions
        {
            File = GetArg(args, "--file"),
            Serial = GetArg(args, "--serial"),
            AdbPath = GetArg(args, "--adb"),
            ServerPath = GetArg(args, "--server"),
            RecordPath = GetArg(args, "--record"),
            SnapshotPath = GetArg(args, "--snapshot"),
            SnapshotDelayMs = GetIntArg(args, "--snapshot-delay", 2000),
            ExitAfterSeconds = GetDoubleArg(args, "--exit-after", 0),
            Software = GetChoiceArg(args, "--software", "--hardware"),
            NoPace = HasArg(args, "--no-pace"),
            Forward = GetChoiceArg(args, "--forward", "--reverse"),
            MaxSize = GetNullableIntArg(args, "--max-size"),
            Bitrate = GetNullableIntArg(args, "--bitrate"),
            MaxFps = GetNullableDoubleArg(args, "--max-fps"),
            VideoCodec = GetArg(args, "--codec")?.Trim().ToLowerInvariant(),
            Audio = GetChoiceArg(args, "--audio", "--no-audio"),
            AudioCodec = GetArg(args, "--audio-codec")?.Trim().ToLowerInvariant(),
            AudioSource = GetArg(args, "--audio-source")?.Trim().ToLowerInvariant(),
            AudioBitRate = GetNullableIntArg(args, "--audio-bitrate"),
            Volume = GetNullableIntArg(args, "--volume"),
            Muted = GetChoiceArg(args, "--mute", "--unmute"),
            AudioBufferMs = GetNullableIntArg(args, "--audio-buffer"),
            LogPath = GetArg(args, "--log"),
            FfmpegPath = GetArg(args, "--ffmpeg"),
            NoDependencyDownload = HasArg(args, "--no-dep-download"),
            NoUpdateCheck = HasArg(args, "--no-update-check"),
            Renderer = GetArg(args, "--renderer")?.Trim().ToLowerInvariant(),
            Fullscreen = GetChoiceArg(args, "--fullscreen", "--windowed"),
            Hud = GetChoiceArg(args, "--hud", "--no-hud"),
            VSync = GetChoiceArg(args, "--vsync", "--no-vsync"),
            Control = GetChoiceArg(args, "--control", "--no-control"),
            TouchInjection = GetTouchInjectionArg(args),
            Keymap = GetChoiceArg(args, "--keymap", "--no-keymap"),
            KeymapAutoSwitch = GetChoiceArg(args, "--keymap-auto", "--no-keymap-auto"),
            KeymapDirectory = GetArg(args, "--keymap-dir"),
            KeymapProfile = GetArg(args, "--keymap-profile"),
            KeymapOverlay = GetChoiceArg(args, "--keymap-overlay", "--no-keymap-overlay"),
        };
    }

    private static string? GetArg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static int? GetNullableIntArg(string[] args, string name)
    {
        var value = GetArg(args, name);
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result)
            ? result
            : null;
    }

    private static double? GetNullableDoubleArg(string[] args, string name)
    {
        var value = GetArg(args, name);
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            ? result
            : null;
    }

    private static int GetIntArg(string[] args, string name, int fallback)
    {
        return GetNullableIntArg(args, name) ?? fallback;
    }

    private static double GetDoubleArg(string[] args, string name, double fallback)
    {
        return GetNullableDoubleArg(args, name) ?? fallback;
    }

    private static bool HasArg(string[] args, string name)
    {
        return args.Any(argument => string.Equals(argument, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Reads --inject. Unknown values are ignored (null) so the persisted settings stay in effect
    /// instead of failing the whole launch.
    /// </summary>
    private static string? GetTouchInjectionArg(string[] args)
    {
        var value = GetArg(args, "--inject")?.Trim().ToLowerInvariant();
        return value is not null && Array.IndexOf(MirrorSettings.TouchInjections, value) >= 0
            ? value
            : null;
    }

    /// <summary>Reads a pair of opposite flags; returns null when neither is present.</summary>
    private static bool? GetChoiceArg(string[] args, string trueFlag, string falseFlag)
    {
        if (HasArg(args, trueFlag))
        {
            return true;
        }

        return HasArg(args, falseFlag) ? false : null;
    }
}
