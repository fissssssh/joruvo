namespace Joruvo.Core.Dependencies;

/// <summary>Native/runtime assets that are not produced by the C# build itself.</summary>
public enum DependencyKind
{
    /// <summary>Android platform-tools <c>adb.exe</c> (+ its two WinUSB helper DLLs).</summary>
    Adb,

    /// <summary>FFmpeg 9.x shared LGPL DLLs used by the video/audio pipeline.</summary>
    Ffmpeg,

    /// <summary>scrcpy-server jar pushed to the device.</summary>
    ScrcpyServer,
}

/// <summary>Stable ids and display names shared by the app, the CLI and the manifest.</summary>
public static class DependencyKinds
{
    /// <summary>All dependencies in the order the bootstrap should install them (small first).</summary>
    public static IReadOnlyList<DependencyKind> All { get; } =
    [
        DependencyKind.Adb,
        DependencyKind.ScrcpyServer,
        DependencyKind.Ffmpeg,
    ];

    /// <summary>Stable id used in the manifest, logs and command line (never localized).</summary>
    public static string Id(DependencyKind kind) => kind switch
    {
        DependencyKind.Adb => "adb",
        DependencyKind.Ffmpeg => "ffmpeg",
        DependencyKind.ScrcpyServer => "scrcpy-server",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>Short human-readable name (English); the WPF UI localizes it separately.</summary>
    public static string DisplayName(DependencyKind kind) => kind switch
    {
        DependencyKind.Adb => "adb",
        DependencyKind.Ffmpeg => "FFmpeg",
        DependencyKind.ScrcpyServer => "scrcpy-server",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static bool TryParse(string? value, out DependencyKind kind)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "adb":
            case "platform-tools":
                kind = DependencyKind.Adb;
                return true;
            case "ffmpeg":
            case "avcodec":
                kind = DependencyKind.Ffmpeg;
                return true;
            case "scrcpy-server":
            case "server":
            case "scrcpy":
                kind = DependencyKind.ScrcpyServer;
                return true;
            default:
                kind = default;
                return false;
        }
    }
}
