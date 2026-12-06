using System.IO;

namespace Joruvo.Core.Media;

/// <summary>
/// Chooses recording file names when a mirror session is re-established. A <c>.joruvo</c> file
/// contains exactly one raw stream (codec id + packets), so a reconnect must continue in a new
/// file instead of appending a second stream header.
/// </summary>
public static class RecordingPaths
{
    /// <summary>
    /// Returns <paramref name="basePath"/> for the first session and <c>name.N.ext</c> for later
    /// sessions (<c>capture.1.joruvo</c>, <c>capture.2.joruvo</c>, …).
    /// </summary>
    public static string ForSession(string basePath, int sessionIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(basePath);
        ArgumentOutOfRangeException.ThrowIfNegative(sessionIndex);
        if (sessionIndex == 0)
        {
            return basePath;
        }

        var directory = Path.GetDirectoryName(basePath);
        var name = Path.GetFileNameWithoutExtension(basePath);
        var extension = Path.GetExtension(basePath);
        var fileName = $"{name}.{sessionIndex}{extension}";
        return string.IsNullOrEmpty(directory) ? fileName : Path.Combine(directory, fileName);
    }
}
