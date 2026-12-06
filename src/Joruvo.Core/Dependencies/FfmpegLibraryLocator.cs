using System.IO;

namespace Joruvo.Core.Dependencies;

/// <summary>
/// Resolves the FFmpeg shared libraries. Kept in Core (and separate from <c>FFmpeg.AutoGen</c>) so
/// the CLI and the dependency bootstrap can detect a usable FFmpeg install without loading it.
/// </summary>
public static class FfmpegLibraryLocator
{
    /// <summary>The exact libavcodec/libavutil/libswscale ABI required by FFmpeg.AutoGen 9.0.</summary>
    private static readonly string[] RequiredLibraries =
    [
        "avcodec-63.dll",
        "avutil-61.dll",
        "swscale-10.dll",
    ];

    /// <summary>Returns the first directory that looks like an FFmpeg shared build, or null.</summary>
    public static string? Locate(string? explicitPath = null)
    {
        foreach (var candidate in Candidates(explicitPath))
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            string full;
            try
            {
                full = Path.GetFullPath(candidate);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
            {
                continue;
            }

            if (HasLibraries(full))
            {
                return full;
            }
        }

        return null;
    }

    /// <summary>True when the directory contains the three DLLs the video pipeline requires.</summary>
    public static bool HasLibraries(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return false;
        }

        try
        {
            return RequiredLibraries.All(library => File.Exists(Path.Combine(directory, library)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The directories probed for FFmpeg, in priority order.</summary>
    public static IReadOnlyList<string?> Candidates(string? explicitPath = null)
    {
        var candidates = new List<string?>();
        void Add(string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) &&
                !candidates.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(path);
            }
        }

        Add(explicitPath);
        Add(Environment.GetEnvironmentVariable("JORUVO_FFMPEG"));

        var baseDirectory = AppContext.BaseDirectory;
        Add(Path.Combine(baseDirectory, "ffmpeg", "win-x64"));
        Add(Path.Combine(baseDirectory, "ffmpeg"));

        var directory = new DirectoryInfo(baseDirectory);
        for (var depth = 0; depth < 8 && directory is not null; depth++, directory = directory.Parent)
        {
            Add(Path.Combine(directory.FullName, "tools", "ffmpeg", "win-x64"));
            Add(Path.Combine(directory.FullName, "tools", "ffmpeg"));
        }

        // Managed download is the last fallback so a developer-provided/bundled build keeps winning.
        Add(DependencyPaths.FfmpegDirectory);

        return candidates;
    }
}
