using System.IO;
using Joruvo.Core.Dependencies;
using FFmpeg.AutoGen;

namespace Joruvo.Media;

/// <summary>Resolves and initializes the native FFmpeg libraries used by the media layer.</summary>
public static class FfmpegRuntime
{
    private static readonly object Gate = new();
    private static bool _initialized;

    /// <summary>Directory containing avcodec/avutil/swscale DLLs, once initialized.</summary>
    public static string? LibraryPath { get; private set; }

    /// <summary>Runtime FFmpeg version string (e.g. "9.1"), once initialized.</summary>
    public static string? VersionInfo { get; private set; }

    public static int AvCodecVersion { get; private set; }

    public static int AvUtilVersion { get; private set; }

    public static void Initialize(string? explicitPath = null)
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            var path = Locate(explicitPath) ?? throw new FileNotFoundException(
                "FFmpeg shared libraries were not found. " +
                $"Expected avcodec-*.dll / avutil-*.dll in \"{DefaultPathHint()}\" or next to the app, " +
                "or pass --ffmpeg <dir> / set JORUVO_FFMPEG. Run `joruvo deps` to download them.");

            ffmpeg.RootPath = path;
            ffmpeg.av_log_set_level(ffmpeg.AV_LOG_ERROR);

            try
            {
                AvCodecVersion = (int)ffmpeg.avcodec_version();
                AvUtilVersion = (int)ffmpeg.avutil_version();
                VersionInfo = ffmpeg.av_version_info();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    $"Failed to load FFmpeg from \"{path}\": {ex.Message}", ex);
            }

            var runtimeMajor = AvCodecVersion >> 16 & 0xFF;
            if (runtimeMajor != ffmpeg.LIBAVCODEC_VERSION_MAJOR)
            {
                throw new InvalidOperationException(
                    $"FFmpeg.Abi mismatch: FFmpeg.AutoGen 9.0 binds libavcodec {ffmpeg.LIBAVCODEC_VERSION_MAJOR}.x " +
                    $"but \"{path}\" provides {runtimeMajor}.x. Use a matching FFmpeg 9.x shared build.");
            }

            LibraryPath = path;
            _initialized = true;
        }
    }

    /// <summary>Returns the first directory that looks like an FFmpeg shared build, or null.</summary>
    public static string? Locate(string? explicitPath = null) => FfmpegLibraryLocator.Locate(explicitPath);

    private static string DefaultPathHint()
    {
        return DependencyPaths.FfmpegDirectory;
    }
}
