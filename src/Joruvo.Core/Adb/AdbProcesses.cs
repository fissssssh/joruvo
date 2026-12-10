using System.ComponentModel;
using System.Diagnostics;

namespace Joruvo.Core.Adb;

/// <summary>
/// Stops adb processes started from a directory. A bundled adb server keeps <c>adb.exe</c> open,
/// so an update or uninstall that replaces the program folder must terminate it first. adb
/// instances from an Android SDK or PATH live elsewhere and are left alone because they do not
/// lock that folder.
/// </summary>
public static class AdbProcesses
{
    /// <summary>
    /// Kills every <c>adb</c> process whose executable lives under <paramref name="directory"/> and
    /// returns how many processes it terminated.
    /// </summary>
    public static int KillFrom(string directory)
    {
        var killed = 0;
        foreach (var process in Process.GetProcessesByName("adb"))
        {
            using (process)
            {
                try
                {
                    var executable = process.MainModule?.FileName;
                    if (!IsUnder(directory, executable))
                    {
                        continue;
                    }

                    process.Kill();
                    process.WaitForExit(3000);
                    killed++;
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or IOException)
                {
                    // The process exited first or belongs to another user; leave it running.
                }
            }
        }

        return killed;
    }

    /// <summary>True when <paramref name="executablePath"/> lives under <paramref name="directory"/>.</summary>
    public static bool IsUnder(string directory, string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        try
        {
            var root = Path.GetFullPath(directory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(executablePath);
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }
}
