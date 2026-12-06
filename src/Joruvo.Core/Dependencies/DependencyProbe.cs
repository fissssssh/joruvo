using System.IO;
using Joruvo.Core.Adb;

namespace Joruvo.Core.Dependencies;

/// <summary>
/// Read-only detection of the runtime dependencies. Uses the exact same locators as the runtime so
/// "present" here means the app will find it later.
/// </summary>
public static class DependencyProbe
{
    public static DependencyStatus Check(DependencyKind kind) => kind switch
    {
        DependencyKind.Adb => CheckAdb(),
        DependencyKind.Ffmpeg => CheckFfmpeg(),
        DependencyKind.ScrcpyServer => CheckServer(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static IReadOnlyList<DependencyStatus> CheckAll()
    {
        var results = new List<DependencyStatus>(DependencyKinds.All.Count);
        foreach (var kind in DependencyKinds.All)
        {
            results.Add(Check(kind));
        }

        return results;
    }

    public static bool IsPresent(DependencyKind kind) => Check(kind).Present;

    public static DependencyStatus CheckAdb()
    {
        var path = AdbLocator.Find();
        if (!AdbLocator.Exists(path))
        {
            return new DependencyStatus(DependencyKind.Adb, false, null, DependencySource.Missing);
        }

        // AdbLocator returns a bare "adb" when it only exists on PATH.
        return new DependencyStatus(
            DependencyKind.Adb,
            true,
            Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : path,
            Describe(path));
    }

    public static DependencyStatus CheckFfmpeg()
    {
        var path = FfmpegLibraryLocator.Locate();
        return path is null
            ? new DependencyStatus(DependencyKind.Ffmpeg, false, null, DependencySource.Missing)
            : new DependencyStatus(DependencyKind.Ffmpeg, true, path, Describe(path));
    }

    public static DependencyStatus CheckServer()
    {
        var path = ScrcpyPaths.TryFindServerJar();
        return path is null
            ? new DependencyStatus(DependencyKind.ScrcpyServer, false, null, DependencySource.Missing)
            : new DependencyStatus(DependencyKind.ScrcpyServer, true, path, Describe(path));
    }

    private static DependencySource Describe(string path)
    {
        return DependencyPaths.IsManagedPath(path)
            ? DependencySource.Managed
            : DependencySource.External;
    }
}
