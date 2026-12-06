using System.IO;
using Joruvo.Core.Dependencies;

namespace Joruvo.Core.Adb;

public static class ScrcpyPaths
{
    /// <summary>
    /// Locate the bundled scrcpy-server.jar. Searches the current directory and its ancestors
    /// (up to 8 levels) for tools/scrcpy-server.jar, then the managed dependency folder.
    /// </summary>
    public static string FindServerJar(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            if (!File.Exists(explicitPath))
            {
                throw new FileNotFoundException($"scrcpy-server.jar not found: {explicitPath}", explicitPath);
            }

            return Path.GetFullPath(explicitPath);
        }

        return TryFindServerJar() ?? throw new FileNotFoundException(
            "scrcpy-server.jar not found. Put it in tools/scrcpy-server.jar, run `joruvo deps`, " +
            "or pass --server <path>.");
    }

    /// <summary>Non-throwing variant of <see cref="FindServerJar(string?)"/>.</summary>
    public static string? TryFindServerJar(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return File.Exists(explicitPath) ? Path.GetFullPath(explicitPath) : null;
        }

        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && directory is not null; i++, directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "tools", "scrcpy-server.jar");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var fromCurrent = Path.Combine(Environment.CurrentDirectory, "tools", "scrcpy-server.jar");
        if (File.Exists(fromCurrent))
        {
            return Path.GetFullPath(fromCurrent);
        }

        var managed = DependencyPaths.ServerJar;
        return File.Exists(managed) ? managed : null;
    }
}
