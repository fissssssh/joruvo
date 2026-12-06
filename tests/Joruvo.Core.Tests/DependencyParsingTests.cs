using System.IO;
using Joruvo.Core.Dependencies;
using Joruvo.Core.Protocol;

namespace Joruvo.Core.Tests;

public sealed class DependencyParsingTests
{
    [Fact]
    public void Sources_ScrcpyVersionMatchesProtocol()
    {
        Assert.Equal(ScrcpyProtocol.ServerVersion, DependencySources.ScrcpyServerVersion);
        Assert.Contains($"v{DependencySources.ScrcpyServerVersion}", DependencySources.ScrcpyServerUri.ToString());
    }

    [Fact]
    public void Paths_UseExplicitRootOverride()
    {
        using var environment = new TempDependencyEnvironment();

        Assert.Equal(environment.Root, DependencyPaths.Root);
        Assert.Equal(Path.Combine(environment.Root, "platform-tools", "adb.exe"), DependencyPaths.AdbExecutable);
        Assert.Equal(Path.Combine(environment.Root, "ffmpeg", "win-x64"), DependencyPaths.FfmpegDirectory);
        Assert.Equal(Path.Combine(environment.Root, "scrcpy-server.jar"), DependencyPaths.ServerJar);
        Assert.True(DependencyPaths.IsManagedPath(DependencyPaths.AdbExecutable));
        Assert.False(DependencyPaths.IsManagedPath(Path.Combine(Path.GetTempPath(), "other", "adb.exe")));
    }

    [Fact]
    public void AndroidRepository_ParsesWindowsPlatformTools()
    {
        var xml = DependencyTestData.AdbRepositoryXml(
            "7fea85bc18d0480bc81d3603952d666f49496e5a",
            8188601,
            "37.0.3",
            "platform-tools_r37.0.3-win.zip");

        var archive = AndroidRepository.ParsePlatformToolsWindows(
            xml,
            DependencySources.AndroidRepositoryBaseUri);

        Assert.NotNull(archive);
        Assert.Equal(
            "https://dl.google.com/android/repository/platform-tools_r37.0.3-win.zip",
            archive!.Uri.ToString());
        Assert.Equal("7fea85bc18d0480bc81d3603952d666f49496e5a", archive.Sha1);
        Assert.Equal(8188601, archive.Size);
        Assert.Equal("37.0.3", archive.Version);
    }

    [Fact]
    public void AndroidRepository_IgnoresOtherPackagesAndHosts()
    {
        var xml = """
            <sdk:sdk-repository xmlns:sdk="http://schemas.android.com/sdk/1.0">
              <remotePackage path="build-tools;36.0.0">
                <archives>
                  <archive>
                    <complete><url>build-tools.zip</url></complete>
                    <host-os>windows</host-os>
                  </archive>
                </archives>
              </remotePackage>
            </sdk:sdk-repository>
            """;

        Assert.Null(AndroidRepository.ParsePlatformToolsWindows(xml, DependencySources.AndroidRepositoryBaseUri));
    }

    [Fact]
    public void FindChecksum_ReadsPublishedFormat()
    {
        var checksums = """
            # generated file
            d45ed2a7abb587cedc85ef9d4b2c9299edeeb8856bebc2112aec8adad1f42c08  ffmpeg-master-latest-win64-lgpl-shared.zip
            904ea2abe24d129594603a046c49659e4a03d1f18973c418e92c3d0e928560be  ffmpeg-n9.1-latest-win64-lgpl-shared-9.1.zip
            """;

        var found = DependencyInstaller.FindChecksum(
            checksums,
            "ffmpeg-n9.1-latest-win64-lgpl-shared-9.1.zip");

        Assert.Equal("904ea2abe24d129594603a046c49659e4a03d1f18973c418e92c3d0e928560be", found);
        Assert.Null(DependencyInstaller.FindChecksum(checksums, "unknown.zip"));
    }

    [Fact]
    public void FfmpegLocator_DetectsCompleteLibrariesOnly()
    {
        using var environment = new TempDependencyEnvironment();
        using var temporary = new TempDirectory();
        foreach (var name in new[] { "avcodec-63.dll", "avutil-61.dll", "swscale-10.dll" })
        {
            File.WriteAllText(Path.Combine(temporary.Path, name), "dll");
        }

        Assert.True(FfmpegLibraryLocator.HasLibraries(temporary.Path));
        Assert.Equal(temporary.Path, FfmpegLibraryLocator.Locate(temporary.Path));

        File.Delete(Path.Combine(temporary.Path, "swscale-10.dll"));
        Assert.False(FfmpegLibraryLocator.HasLibraries(temporary.Path));
        Assert.Null(FfmpegLibraryLocator.Locate(temporary.Path));
    }

    [Fact]
    public void FfmpegLocator_RejectsWrongAbiMajor()
    {
        using var environment = new TempDependencyEnvironment();
        using var temporary = new TempDirectory();
        foreach (var name in new[] { "avcodec-62.dll", "avutil-61.dll", "swscale-10.dll" })
        {
            File.WriteAllText(Path.Combine(temporary.Path, name), "dll");
        }

        Assert.False(FfmpegLibraryLocator.HasLibraries(temporary.Path));
        Assert.Null(FfmpegLibraryLocator.Locate(temporary.Path));
    }

    [Fact]
    public void Manifest_RoundTripsAndIgnoresCorruptFiles()
    {
        using var temporary = new TempDirectory();
        var path = Path.Combine(temporary.Path, "manifest.json");
        var manifest = new DependencyManifest();
        manifest.Dependencies["ffmpeg"] = new DependencyInstallRecord(
            "ffmpeg",
            "https://example.invalid/ffmpeg.zip",
            "9.1",
            "abc",
            DateTimeOffset.UtcNow);
        manifest.Save(path);

        var loaded = DependencyManifest.Load(path);
        Assert.True(loaded.Dependencies.TryGetValue("ffmpeg", out var record));
        Assert.Equal("9.1", record!.Version);

        File.WriteAllText(path, "{ not json");
        Assert.Empty(DependencyManifest.Load(path).Dependencies);
    }

    [Fact]
    public void Probe_FindsManagedServerJar()
    {
        using var environment = new TempDependencyEnvironment();
        File.WriteAllBytes(DependencyPaths.ServerJar, [1, 2, 3]);

        var status = DependencyProbe.Check(DependencyKind.ScrcpyServer);

        Assert.True(status.Present);
        Assert.NotNull(status.Path);
        Assert.True(File.Exists(status.Path));
    }

    [Fact]
    public void Probe_SeesExplicitFfmpegDirectory()
    {
        using var environment = new TempDependencyEnvironment();
        var previous = Environment.GetEnvironmentVariable("JORUVO_FFMPEG");
        try
        {
            Directory.CreateDirectory(DependencyPaths.FfmpegDirectory);
            foreach (var name in new[] { "avcodec-63.dll", "avutil-61.dll", "swscale-10.dll" })
            {
                File.WriteAllText(Path.Combine(DependencyPaths.FfmpegDirectory, name), "dll");
            }

            Environment.SetEnvironmentVariable("JORUVO_FFMPEG", DependencyPaths.FfmpegDirectory);
            var status = DependencyProbe.Check(DependencyKind.Ffmpeg);
            Assert.True(status.Present);
            Assert.Equal(DependencyPaths.FfmpegDirectory, status.Path);
            Assert.Equal(DependencySource.Managed, status.Source);
        }
        finally
        {
            Environment.SetEnvironmentVariable("JORUVO_FFMPEG", previous);
        }
    }
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "joruvo-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }
}
