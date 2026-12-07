using Joruvo.Core.Protocol;

namespace Joruvo.Core.Dependencies;

/// <summary>
/// Pinned download sources and integrity data. Artifacts come from their official vendor (Google for
/// platform-tools, BtbN's official FFmpeg builds, Genymobile for scrcpy) or, in
/// <see cref="DependencySourceMode.Auto"/>, from public domestic mirrors of the very same files;
/// nothing is redistributed by this repository.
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

    /// <summary>
    /// Public GitHub acceleration prefixes, tried in order before the official endpoint. Each one
    /// forwards the official URL unchanged, so the pinned SHA-256 checks still apply.
    /// </summary>
    public static IReadOnlyList<Uri> DomesticGitHubProxies { get; } =
    [
        new Uri("https://gh-proxy.com/"),
        new Uri("https://ghproxy.net/"),
        new Uri("https://gh-proxy.org/"),
    ];

    /// <summary>Fixed CNB release tag that holds the mirrored FFmpeg archive, checksums and jar.</summary>
    public const string CnbMirrorTag = "deps-2026-12";

    /// <summary>CNB-hosted scrcpy-server jar (byte-identical to the official v5.0.1 asset).</summary>
    public static readonly Uri CnbScrcpyServerUri = new(
        $"https://cnb.cool/fissssssh/joruvo-deps/-/releases/download/{CnbMirrorTag}/" +
        "scrcpy-server.jar");

    /// <summary>CNB-hosted FFmpeg archive; a fixed snapshot rather than the upstream "latest".</summary>
    public static readonly Uri CnbFfmpegArchiveUri = new(
        $"https://cnb.cool/fissssssh/joruvo-deps/-/releases/download/{CnbMirrorTag}/" +
        "ffmpeg-n9.1-latest-win64-lgpl-shared-9.1.zip");

    /// <summary>Checksums file published next to the CNB copy of the FFmpeg archive.</summary>
    public static readonly Uri CnbFfmpegChecksumsUri = new(
        $"https://cnb.cool/fissssssh/joruvo-deps/-/releases/download/{CnbMirrorTag}/" +
        "checksums.sha256");

    /// <summary>
    /// Tencent Cloud's byte-for-byte mirror of Google's Android SDK repository (index and archives),
    /// so the index-provided SHA-1 still verifies the downloaded platform-tools archive.
    /// </summary>
    public static Uri DomesticAndroidRepositoryBaseUri { get; } =
        new("https://mirrors.cloud.tencent.com/AndroidSDK/");

    /// <summary>Ordered candidates for <paramref name="mode"/>; the official endpoint is always last.</summary>
    public static DependencyDownloadPlan CreatePlan(DependencySourceMode mode)
    {
        var github = new List<DependencyGitHubSource>(DomesticGitHubProxies.Count + 2);
        var android = new List<DependencyAndroidSource>(2);

        if (mode == DependencySourceMode.Auto)
        {
            github.Add(new DependencyGitHubSource(
                "CNB 镜像",
                CnbScrcpyServerUri,
                CnbFfmpegArchiveUri,
                CnbFfmpegChecksumsUri));

            foreach (var proxy in DomesticGitHubProxies)
            {
                github.Add(new DependencyGitHubSource(
                    proxy.Host,
                    Through(proxy, ScrcpyServerUri),
                    Through(proxy, FfmpegArchiveUri),
                    Through(proxy, FfmpegChecksumsUri)));
            }

            android.Add(new DependencyAndroidSource(
                "腾讯云镜像",
                new Uri(DomesticAndroidRepositoryBaseUri, "repository2-1.xml"),
                DomesticAndroidRepositoryBaseUri,
                new Uri(DomesticAndroidRepositoryBaseUri, "platform-tools-latest-windows.zip")));
        }

        github.Add(new DependencyGitHubSource(
            "官方源",
            ScrcpyServerUri,
            FfmpegArchiveUri,
            FfmpegChecksumsUri));
        android.Add(new DependencyAndroidSource(
            "官方源",
            AndroidRepositoryUri,
            AndroidRepositoryBaseUri,
            AndroidPlatformToolsLatestUri));

        return new DependencyDownloadPlan(github, android);
    }

    /// <summary>Builds <c>&lt;proxy&gt;&lt;official absolute URL&gt;</c>, the prefix format every proxy uses.</summary>
    private static Uri Through(Uri proxy, Uri official)
    {
        return new Uri(proxy.AbsoluteUri + official.AbsoluteUri);
    }
}
