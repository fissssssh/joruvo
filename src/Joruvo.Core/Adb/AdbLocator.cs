using Joruvo.Core.Dependencies;

namespace Joruvo.Core.Adb;

public static class AdbLocator
{
    /// <summary>
    /// Resolve adb from an explicit path, the ADB env var, a bundled tools/adb folder, the Android
    /// SDK roots, the default per-user SDK location, the managed dependency folder downloaded by
    /// Joruvo, or finally just "adb" (resolved through PATH).
    /// </summary>
    public static string Find(string? explicitPath = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return explicitPath.Trim();
        }

        var fromEnv = Environment.GetEnvironmentVariable("ADB");
        if (!string.IsNullOrWhiteSpace(fromEnv) && File.Exists(fromEnv))
        {
            return fromEnv;
        }

        foreach (var candidate in BundleCandidates(AppContext.BaseDirectory))
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        foreach (var rootVariable in new[] { "ANDROID_SDK_ROOT", "ANDROID_HOME" })
        {
            var root = Environment.GetEnvironmentVariable(rootVariable);
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            var candidate = Path.Combine(root, "platform-tools", "adb.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var defaultSdk = Path.Combine(localAppData, "Android", "Sdk", "platform-tools", "adb.exe");
        if (File.Exists(defaultSdk))
        {
            return defaultSdk;
        }

        // Downloaded by the dependency bootstrap; never installed into PATH or Program Files.
        if (File.Exists(DependencyPaths.AdbExecutable))
        {
            return DependencyPaths.AdbExecutable;
        }

        foreach (var candidate in BundleCandidates(Environment.CurrentDirectory))
        {
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return "adb";
    }

    /// <summary>True when the path exists or the bare command is resolvable through PATH.</summary>
    public static bool Exists(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        if (File.Exists(path))
        {
            return true;
        }

        if (Path.IsPathFullyQualified(path))
        {
            return false;
        }

        var pathVariable = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathVariable))
        {
            return false;
        }

        foreach (var directory in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var candidate in new[] { path, path + ".exe" })
            {
                try
                {
                    if (File.Exists(Path.Combine(directory.Trim(), candidate)))
                    {
                        return true;
                    }
                }
                catch (ArgumentException)
                {
                    // Malformed PATH entry; ignore it.
                }
            }
        }

        return false;
    }

    private static IEnumerable<string> BundleCandidates(string startDirectory)
    {
        var directory = new DirectoryInfo(startDirectory);
        for (var i = 0; i < 6 && directory is not null; i++, directory = directory.Parent)
        {
            yield return Path.Combine(directory.FullName, "tools", "adb", "adb.exe");
            yield return Path.Combine(directory.FullName, "tools", "platform-tools", "adb.exe");
            yield return Path.Combine(directory.FullName, "platform-tools", "adb.exe");
        }
    }
}
