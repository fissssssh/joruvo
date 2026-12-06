using System.IO;

namespace Joruvo.Core.Dependencies;

/// <summary>
/// Per-user (never system-wide) locations for downloaded runtime dependencies. Nothing here is
/// installed into PATH, the registry or Program Files; the whole tree can be deleted at any time.
///
/// Resolution order for the root:
/// <list type="number">
///   <item><c>JORUVO_DEPS</c> (explicit portable/tests override),</item>
///   <item><c>JORUVO_DATA_DIR\deps</c> (the portable data directory used by the app),</item>
///   <item><c>%LOCALAPPDATA%\Joruvo\deps</c>.</item>
/// </list>
/// </summary>
public static class DependencyPaths
{
    public const string RootEnvironmentVariable = "JORUVO_DEPS";

    public const string DataDirectoryEnvironmentVariable = "JORUVO_DATA_DIR";

    /// <summary>Directory that holds the downloaded dependencies.</summary>
    public static string Root => ResolveRoot();

    /// <summary>Directory that holds per-user data (settings, keymaps and the dependency tree).</summary>
    public static string DataDirectory => ResolveDataDirectory();

    /// <summary>Platform-tools folder containing <c>adb.exe</c>.</summary>
    public static string AdbDirectory => Path.Combine(Root, "platform-tools");

    /// <summary>Full path of the downloaded <c>adb.exe</c>.</summary>
    public static string AdbExecutable => Path.Combine(AdbDirectory, "adb.exe");

    /// <summary>FFmpeg shared-DLL folder (same layout as the published <c>ffmpeg/win-x64</c>).</summary>
    public static string FfmpegDirectory => Path.Combine(Root, "ffmpeg", "win-x64");

    /// <summary>Downloaded scrcpy-server jar.</summary>
    public static string ServerJar => Path.Combine(Root, "scrcpy-server.jar");

    /// <summary>JSON record of what was installed, when and from where (best effort).</summary>
    public static string ManifestFile => Path.Combine(Root, "manifest.json");

    /// <summary>Parent folder for in-progress extract/download work.</summary>
    public static string StagingRoot => Path.Combine(Root, ".staging");

    /// <summary>File that makes concurrent installs from two processes safe.</summary>
    public static string LockFile => Path.Combine(Root, ".lock");

    /// <summary>The file or directory that must exist for <paramref name="kind"/> to be usable.</summary>
    public static string TargetPath(DependencyKind kind) => kind switch
    {
        DependencyKind.Adb => AdbExecutable,
        DependencyKind.Ffmpeg => FfmpegDirectory,
        DependencyKind.ScrcpyServer => ServerJar,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>Directory that receives the extracted artifact for <paramref name="kind"/>.</summary>
    public static string InstallDirectory(DependencyKind kind) => kind switch
    {
        DependencyKind.Adb => AdbDirectory,
        DependencyKind.Ffmpeg => FfmpegDirectory,
        DependencyKind.ScrcpyServer => Root,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>True when <paramref name="path"/> lives inside the managed dependency tree.</summary>
    public static bool IsManagedPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            var root = Path.GetFullPath(Root)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(path);
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Resolves the dependency root without caching so the env-var override stays testable.</summary>
    public static string ResolveRoot()
    {
        var custom = Environment.GetEnvironmentVariable(RootEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(custom) && TryGetFullPath(custom, out var full))
        {
            return full;
        }

        return Path.Combine(DataDirectory, "deps");
    }

    /// <summary>Same data directory rules as <c>AppPaths</c>, kept in Core for CLI/tooling reuse.</summary>
    public static string ResolveDataDirectory()
    {
        var custom = Environment.GetEnvironmentVariable(DataDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(custom) && TryGetFullPath(custom, out var full))
        {
            return full;
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(AppContext.BaseDirectory, "JoruvoData");
        }

        return Path.Combine(localAppData, "Joruvo");
    }

    private static bool TryGetFullPath(string path, out string full)
    {
        try
        {
            full = Path.GetFullPath(path.Trim());
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            full = string.Empty;
            return false;
        }
    }
}
