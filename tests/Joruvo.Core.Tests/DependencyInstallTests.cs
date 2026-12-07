using System.IO;
using Joruvo.Core.Dependencies;

namespace Joruvo.Core.Tests;

public sealed class DependencyInstallTests
{
    [Fact]
    public async Task EnsureFfmpeg_InstallsVerifiedLibraries()
    {
        using var environment = new TempDependencyEnvironment();
        var zip = DependencyTestData.FfmpegZip();
        var checksums =
            $"{DependencyTestData.Sha256Hex(zip)}  {DependencyTestData.FfmpegArchiveFileName}\n";
        var handler = new StubHttpMessageHandler()
            .AddText(DependencySources.FfmpegChecksumsUri, checksums)
            .Add(DependencySources.FfmpegArchiveUri, zip);
        using var manager = new DependencyManager(handler, DependencySourceMode.Official);
        var progress = new RecordingProgress();

        var result = await manager.EnsureAsync(DependencyKind.Ffmpeg, force: true, progress);

        Assert.True(result.Ready, result.Error);
        Assert.Equal(DependencyInstallOutcome.Installed, result.Outcome);
        foreach (var library in DependencySources.FfmpegRequiredLibraries)
        {
            Assert.True(File.Exists(Path.Combine(DependencyPaths.FfmpegDirectory, library)), library);
        }

        Assert.True(File.Exists(Path.Combine(DependencyPaths.FfmpegDirectory, "LICENSE.txt")));
        Assert.Contains(
            progress.Values,
            value => value.Phase == DependencyPhase.Downloading && value.TotalBytes == zip.Length);
        Assert.Contains(progress.Values, value => value.Phase == DependencyPhase.Completed);

        var manifest = DependencyManifest.Load(DependencyPaths.ManifestFile);
        Assert.True(manifest.Dependencies.TryGetValue("ffmpeg", out var record));
        Assert.Equal(DependencyTestData.Sha256Hex(zip), record!.Sha256);
    }

    [Fact]
    public async Task EnsureFfmpeg_ChecksumMismatch_FailsWithoutInstalling()
    {
        using var environment = new TempDependencyEnvironment();
        var zip = DependencyTestData.FfmpegZip();
        var checksums =
            $"{new string('a', 64)}  {DependencyTestData.FfmpegArchiveFileName}\n";
        var handler = new StubHttpMessageHandler()
            .AddText(DependencySources.FfmpegChecksumsUri, checksums)
            .Add(DependencySources.FfmpegArchiveUri, zip);
        using var manager = new DependencyManager(handler, DependencySourceMode.Official);

        var result = await manager.EnsureAsync(DependencyKind.Ffmpeg, force: true);

        Assert.Equal(DependencyInstallOutcome.Failed, result.Outcome);
        Assert.Contains("校验失败", result.Error);
        Assert.False(Directory.Exists(DependencyPaths.FfmpegDirectory));
        Assert.False(File.Exists(DependencyPaths.ManifestFile));
    }

    [Fact]
    public async Task EnsureFfmpeg_WrongLayout_FailsWithoutInstalling()
    {
        using var environment = new TempDependencyEnvironment();
        var zip = DependencyTestData.CreateZip(
            ("ffmpeg-n9.1-latest-win64-lgpl-shared-9.1/bin/avcodec-63.dll", [1, 2, 3]));
        var checksums =
            $"{DependencyTestData.Sha256Hex(zip)}  {DependencyTestData.FfmpegArchiveFileName}\n";
        var handler = new StubHttpMessageHandler()
            .AddText(DependencySources.FfmpegChecksumsUri, checksums)
            .Add(DependencySources.FfmpegArchiveUri, zip);
        using var manager = new DependencyManager(handler, DependencySourceMode.Official);

        var result = await manager.EnsureAsync(DependencyKind.Ffmpeg, force: true);

        Assert.Equal(DependencyInstallOutcome.Failed, result.Outcome);
        Assert.Contains("avutil-61.dll", result.Error);
        Assert.False(Directory.Exists(DependencyPaths.FfmpegDirectory));
    }

    [Fact]
    public async Task EnsureAdb_InstallsVerifiedPlatformTools()
    {
        using var environment = new TempDependencyEnvironment();
        const string revision = "37.0.3";
        var zip = DependencyTestData.AdbZip(revision);
        var sha1 = DependencyTestData.Sha1Hex(zip);
        var archiveUri = new Uri(
            "https://dl.google.com/android/repository/platform-tools_r37.0.3-win.zip");
        var xml = DependencyTestData.AdbRepositoryXml(
            sha1,
            zip.Length,
            revision,
            "platform-tools_r37.0.3-win.zip");
        var handler = new StubHttpMessageHandler()
            .AddText(DependencySources.AndroidRepositoryUri, xml)
            .Add(archiveUri, zip);
        using var manager = new DependencyManager(handler, DependencySourceMode.Official);

        var result = await manager.EnsureAsync(DependencyKind.Adb, force: true);

        Assert.True(result.Ready, result.Error);
        Assert.Equal(revision, result.Version);
        Assert.True(File.Exists(DependencyPaths.AdbExecutable));
        Assert.True(File.Exists(Path.Combine(DependencyPaths.AdbDirectory, "AdbWinApi.dll")));
        Assert.True(File.Exists(Path.Combine(DependencyPaths.AdbDirectory, "AdbWinUsbApi.dll")));
        Assert.Equal((byte)'M', File.ReadAllBytes(DependencyPaths.AdbExecutable)[0]);
        Assert.Contains(handler.RequestedUris, uri => uri == archiveUri.ToString());

        var manifest = DependencyManifest.Load(DependencyPaths.ManifestFile);
        Assert.True(manifest.Dependencies.TryGetValue("adb", out var record));
        Assert.Equal(revision, record!.Version);
    }

    [Fact]
    public async Task EnsureAdb_ChecksumMismatch_LeavesNoInstall()
    {
        using var environment = new TempDependencyEnvironment();
        var zip = DependencyTestData.AdbZip("37.0.3");
        var archiveUri = new Uri(
            "https://dl.google.com/android/repository/platform-tools_r37.0.3-win.zip");
        var xml = DependencyTestData.AdbRepositoryXml(
            "0000000000000000000000000000000000000000",
            zip.Length,
            "37.0.3",
            "platform-tools_r37.0.3-win.zip");
        var handler = new StubHttpMessageHandler()
            .AddText(DependencySources.AndroidRepositoryUri, xml)
            .Add(archiveUri, zip);
        using var manager = new DependencyManager(handler, DependencySourceMode.Official);

        var result = await manager.EnsureAsync(DependencyKind.Adb, force: true);

        Assert.Equal(DependencyInstallOutcome.Failed, result.Outcome);
        Assert.Contains("校验失败", result.Error);
        Assert.False(File.Exists(DependencyPaths.AdbExecutable));
        Assert.False(Directory.Exists(DependencyPaths.AdbDirectory));
    }

    [Fact]
    public async Task EnsureServer_UsesPinnedSha256()
    {
        using var environment = new TempDependencyEnvironment();
        var jar = File.ReadAllBytes(Path.Combine(
            DependencyTestData.RepoRoot(),
            "tools",
            "scrcpy-server.jar"));
        Assert.Equal(
            DependencySources.ScrcpyServerSha256,
            DependencyTestData.Sha256Hex(jar));

        var handler = new StubHttpMessageHandler()
            .Add(DependencySources.ScrcpyServerUri, jar);
        using var manager = new DependencyManager(handler, DependencySourceMode.Official);

        var result = await manager.EnsureAsync(DependencyKind.ScrcpyServer, force: true);

        Assert.True(result.Ready, result.Error);
        Assert.True(File.Exists(DependencyPaths.ServerJar));
        Assert.Equal(jar, await File.ReadAllBytesAsync(DependencyPaths.ServerJar));
        Assert.Equal(DependencySources.ScrcpyServerVersion, result.Version);
    }

    [Fact]
    public async Task EnsureServer_RejectsTamperedJar()
    {
        using var environment = new TempDependencyEnvironment();
        var jar = File.ReadAllBytes(Path.Combine(
            DependencyTestData.RepoRoot(),
            "tools",
            "scrcpy-server.jar"));
        jar[0] ^= 0xFF;

        var handler = new StubHttpMessageHandler()
            .Add(DependencySources.ScrcpyServerUri, jar);
        using var manager = new DependencyManager(handler, DependencySourceMode.Official);

        var result = await manager.EnsureAsync(DependencyKind.ScrcpyServer, force: true);

        Assert.Equal(DependencyInstallOutcome.Failed, result.Outcome);
        Assert.Contains("校验失败", result.Error);
        Assert.False(File.Exists(DependencyPaths.ServerJar));
    }

    [Fact]
    public async Task Ensure_ExistingDependency_IsNotDownloadedAgain()
    {
        using var environment = new TempDependencyEnvironment();
        Directory.CreateDirectory(DependencyPaths.AdbDirectory);
        File.WriteAllBytes(DependencyPaths.AdbExecutable, [0x4D, 0x5A]);
        var handler = new StubHttpMessageHandler();
        using var manager = new DependencyManager(handler, DependencySourceMode.Official);

        var result = await manager.EnsureAsync(DependencyKind.Adb);

        Assert.Equal(DependencyInstallOutcome.AlreadyPresent, result.Outcome);
        Assert.Empty(handler.RequestedUris);
    }
}
