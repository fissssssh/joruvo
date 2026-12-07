using System.IO;
using Joruvo.Core.Dependencies;

namespace Joruvo.Core.Tests;

/// <summary>
/// Fallback behaviour when the domestic sources are unreachable, broken or serve different bytes:
/// the official endpoint must still produce a verified install, and the manifest must record the
/// endpoint that actually delivered the bytes.
/// </summary>
public sealed class DependencyFallbackTests
{
    [Fact]
    public async Task Server_FallsBackToOfficialWhenDomesticSourcesFail()
    {
        using var environment = new TempDependencyEnvironment();
        var jar = RepoServerJar();
        var plan = DependencySources.CreatePlan(DependencySourceMode.Auto);
        var official = plan.GitHub[^1];
        var handler = new StubHttpMessageHandler().Add(official.ScrcpyServer, jar);
        using var manager = new DependencyManager(handler);

        var result = await manager.EnsureAsync(DependencyKind.ScrcpyServer, force: true);

        Assert.True(result.Ready, result.Error);
        Assert.Equal(plan.GitHub[0].ScrcpyServer.ToString(), handler.RequestedUris[0]);
        Assert.Equal(official.ScrcpyServer.ToString(), handler.RequestedUris[^1]);
        Assert.Equal(plan.GitHub.Count, handler.RequestedUris.Count);
        Assert.Equal(jar, await File.ReadAllBytesAsync(DependencyPaths.ServerJar));

        var record = DependencyManifest.Load(DependencyPaths.ManifestFile).Dependencies["scrcpy-server"];
        Assert.Equal(official.ScrcpyServer.ToString(), record.Source);
    }

    [Fact]
    public async Task Server_RejectsTamperedDomesticJarAndUsesOfficial()
    {
        using var environment = new TempDependencyEnvironment();
        var jar = RepoServerJar();
        var tampered = (byte[])jar.Clone();
        tampered[0] ^= 0xFF;

        var plan = DependencySources.CreatePlan(DependencySourceMode.Auto);
        var handler = new StubHttpMessageHandler();
        foreach (var source in plan.GitHub.Take(plan.GitHub.Count - 1))
        {
            handler.Add(source.ScrcpyServer, tampered);
        }

        handler.Add(plan.GitHub[^1].ScrcpyServer, jar);
        using var manager = new DependencyManager(handler);

        var result = await manager.EnsureAsync(DependencyKind.ScrcpyServer, force: true);

        Assert.True(result.Ready, result.Error);
        Assert.Equal(jar, await File.ReadAllBytesAsync(DependencyPaths.ServerJar));
        var record = DependencyManifest.Load(DependencyPaths.ManifestFile).Dependencies["scrcpy-server"];
        Assert.Equal(plan.GitHub[^1].ScrcpyServer.ToString(), record.Source);
    }

    [Fact]
    public async Task Server_ReportsEverySourceWhenAllSourcesFail()
    {
        using var environment = new TempDependencyEnvironment();
        var plan = DependencySources.CreatePlan(DependencySourceMode.Auto);
        var handler = new StubHttpMessageHandler();
        using var manager = new DependencyManager(handler);

        var result = await manager.EnsureAsync(DependencyKind.ScrcpyServer, force: true);

        Assert.Equal(DependencyInstallOutcome.Failed, result.Outcome);
        Assert.Contains(plan.GitHub[0].Name, result.Error);
        Assert.Contains("官方源", result.Error);
        Assert.Contains($"已尝试 {plan.GitHub.Count} 个下载源", result.Error);
        Assert.False(File.Exists(DependencyPaths.ServerJar));
    }

    [Fact]
    public async Task Adb_FallsBackToOfficialRepositoryWhenDomesticIndexFails()
    {
        using var environment = new TempDependencyEnvironment();
        const string revision = "37.0.3";
        var zip = DependencyTestData.AdbZip(revision);
        var archiveUri = new Uri(
            "https://dl.google.com/android/repository/platform-tools_r37.0.3-win.zip");
        var xml = DependencyTestData.AdbRepositoryXml(
            DependencyTestData.Sha1Hex(zip),
            zip.Length,
            revision,
            "platform-tools_r37.0.3-win.zip");
        var plan = DependencySources.CreatePlan(DependencySourceMode.Auto);
        var handler = new StubHttpMessageHandler()
            .AddText(plan.Android[^1].RepositoryIndex, xml)
            .Add(archiveUri, zip);
        using var manager = new DependencyManager(handler);

        var result = await manager.EnsureAsync(DependencyKind.Adb, force: true);

        Assert.True(result.Ready, result.Error);
        Assert.Equal(revision, result.Version);
        Assert.Contains(plan.Android[0].RepositoryIndex.ToString(), handler.RequestedUris);
        var record = DependencyManifest.Load(DependencyPaths.ManifestFile).Dependencies["adb"];
        Assert.Equal(archiveUri.ToString(), record.Source);
    }

    [Fact]
    public async Task Ffmpeg_FallsBackToOfficialChecksumsAndArchive()
    {
        using var environment = new TempDependencyEnvironment();
        var zip = DependencyTestData.FfmpegZip();
        var checksums =
            $"{DependencyTestData.Sha256Hex(zip)}  {DependencyTestData.FfmpegArchiveFileName}\n";
        var plan = DependencySources.CreatePlan(DependencySourceMode.Auto);
        var official = plan.GitHub[^1];
        var handler = new StubHttpMessageHandler()
            .AddText(official.FfmpegChecksums, checksums)
            .Add(official.FfmpegArchive, zip);
        using var manager = new DependencyManager(handler);

        var result = await manager.EnsureAsync(DependencyKind.Ffmpeg, force: true);

        Assert.True(result.Ready, result.Error);
        Assert.True(File.Exists(Path.Combine(DependencyPaths.FfmpegDirectory, "avcodec-63.dll")));
        var record = DependencyManifest.Load(DependencyPaths.ManifestFile).Dependencies["ffmpeg"];
        Assert.Equal(official.FfmpegArchive.ToString(), record.Source);
    }

    private static byte[] RepoServerJar()
    {
        return File.ReadAllBytes(Path.Combine(
            DependencyTestData.RepoRoot(),
            "tools",
            "scrcpy-server.jar"));
    }
}
