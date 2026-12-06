using System.IO;
using Joruvo.Media;
using FFmpeg.AutoGen;

namespace Joruvo.Media.Tests;

public sealed class FfmpegRuntimeTests
{
    [Fact]
    public void Locate_MissingDirectory_FallsBackOrReturnsNull()
    {
        var missing = Path.Combine(Path.GetTempPath(), "joruvo-no-ffmpeg-" + Guid.NewGuid().ToString("N"));
        var located = FfmpegRuntime.Locate(missing);

        // A repository build may ship tools/ffmpeg next to the solution; then the documented
        // fallback search must find a valid avcodec instead of returning null.
        if (located is not null)
        {
            Assert.NotEmpty(Directory.GetFiles(located, "avcodec-*.dll"));
        }
    }

    [Fact]
    public void Locate_FindsBundledFfmpeg_WhenPresent()
    {
        var path = TestEnvironment.FfmpegPath();
        if (path is null)
        {
            return;
        }

        var located = FfmpegRuntime.Locate(path);
        Assert.NotNull(located);
        Assert.NotEmpty(Directory.GetFiles(located!, "avcodec-*.dll"));
        Assert.NotEmpty(Directory.GetFiles(located!, "avutil-*.dll"));
    }

    [Fact]
    public void Initialize_LoadsExpectedAbi()
    {
        var path = TestEnvironment.FfmpegPath();
        if (path is null)
        {
            return;
        }

        FfmpegRuntime.Initialize(path);

        Assert.False(string.IsNullOrWhiteSpace(FfmpegRuntime.VersionInfo));
        Assert.NotNull(FfmpegRuntime.LibraryPath);
        Assert.Equal(ffmpeg.LIBAVCODEC_VERSION_MAJOR, FfmpegRuntime.AvCodecVersion >> 16 & 0xFF);
    }
}

internal static class TestEnvironment
{
    private static string AssemblyDirectory =>
        Path.GetDirectoryName(typeof(TestEnvironment).Assembly.Location) ?? AppContext.BaseDirectory;

    public static string RepoRoot()
    {
        var directory = new DirectoryInfo(AssemblyDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Joruvo.slnx")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        return AssemblyDirectory;
    }

    public static string? FfmpegPath()
    {
        var path = Path.Combine(RepoRoot(), "tools", "ffmpeg", "win-x64");
        return Directory.Exists(path) && File.Exists(Path.Combine(path, "avcodec-63.dll"))
            ? path
            : null;
    }

    public static string? RecordingFixture()
    {
        var path = Path.Combine(AssemblyDirectory, "assets", "test-320x180.joruvo");
        return File.Exists(path) ? path : null;
    }
}
