using Joruvo.Core.Protocol;

namespace Joruvo.Core.Dependencies;

/// <summary>
/// Pinned download sources and integrity data. Every artifact is downloaded from its official
/// vendor (Google for platform-tools, BtbN's official FFmpeg builds, Genymobile for scrcpy) over
/// HTTPS; nothing is redistributed by this repository.
/// </summary>
public static class DependencySources
{
    /// <summary>Must match <see cref="ScrcpyProtocol.ServerVersion"/> (checked by tests).</summary>
    public const string ScrcpyServerVersion = "5.0.1";

    public const string ScrcpyServerSha256 =
        "764eb6f79811d5211fe9df341120882ba9994c7a61b897d7bf3fb662e53bc536";

    public static readonly Uri ScrcpyServerUri = new(
        $"https://github.com/Genymobile/scrcpy/releases/download/v{ScrcpyServerVersion}/" +
        $"scrcpy-server-v{ScrcpyServerVersion}");

    /// <summary>Official BtbN "latest" build: FFmpeg 9.1, LGPL, shared, win64.</summary>
    public static readonly Uri FfmpegArchiveUri = new(
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/" +
        "ffmpeg-n9.1-latest-win64-lgpl-shared-9.1.zip");

    /// <summary>Release-published SHA-256 list that covers <see cref="FfmpegArchiveUri"/>.</summary>
    public static readonly Uri FfmpegChecksumsUri = new(
        "https://github.com/BtbN/FFmpeg-Builds/releases/download/latest/checksums.sha256");

    /// <summary>Library names the app (FFmpeg.AutoGen 9.0) requires after extraction.</summary>
    public static IReadOnlyList<string> FfmpegRequiredLibraries { get; } =
    [
        "avcodec-63.dll",
        "avutil-61.dll",
        "swscale-10.dll",
        "swresample-7.dll",
    ];

    /// <summary>Google's SDK repository index; contains the platform-tools URL + SHA-1.</summary>
    public static readonly Uri AndroidRepositoryUri = new(
        "https://dl.google.com/android/repository/repository2-1.xml");

    public static readonly Uri AndroidRepositoryBaseUri = new(
        "https://dl.google.com/android/repository/");

    /// <summary>Fallback when the repository index cannot be parsed or reached.</summary>
    public static readonly Uri AndroidPlatformToolsLatestUri = new(
        "https://dl.google.com/android/repository/platform-tools-latest-windows.zip");

    public const string AndroidPlatformToolsPackage = "platform-tools";

    public const string WindowsHostOs = "windows";
}
