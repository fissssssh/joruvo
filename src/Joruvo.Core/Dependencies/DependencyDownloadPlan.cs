namespace Joruvo.Core.Dependencies;

/// <summary>One source for the two GitHub-hosted assets (scrcpy-server and FFmpeg).</summary>
public sealed record DependencyGitHubSource(
    string Name,
    Uri ScrcpyServer,
    Uri FfmpegArchive,
    Uri FfmpegChecksums);

/// <summary>One Android SDK repository source for platform-tools.</summary>
public sealed record DependencyAndroidSource(
    string Name,
    Uri RepositoryIndex,
    Uri RepositoryBase,
    Uri PlatformToolsLatest);

/// <summary>
/// Ordered download candidates for one install. The installer walks the lists in order and only
/// reports failure when every candidate failed; integrity checks stay mandatory for each one.
/// </summary>
public sealed record DependencyDownloadPlan(
    IReadOnlyList<DependencyGitHubSource> GitHub,
    IReadOnlyList<DependencyAndroidSource> Android);
