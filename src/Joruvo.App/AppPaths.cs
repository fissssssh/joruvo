using System.IO;

namespace Joruvo.App;

/// <summary>
/// Per-user data locations. <c>JORUVO_DATA_DIR</c> overrides everything, which makes portable
/// installs and automated tests possible without touching %LOCALAPPDATA%.
/// </summary>
public static class AppPaths
{
    private static readonly string ResolvedDataDirectory = ResolveDataDirectory();

    public static string DataDirectory => ResolvedDataDirectory;

    public static string SettingsFile => Path.Combine(ResolvedDataDirectory, "settings.json");

    public static string DefaultLogFile => Path.Combine(ResolvedDataDirectory, "app.log");

    /// <summary>Per-user keymap profiles (seeded from the bundled <c>keymaps</c> folder on first run).</summary>
    public static string KeymapsDirectory => Path.Combine(ResolvedDataDirectory, "keymaps");

    /// <summary>Downloaded update installers, kept until the user installs or deletes them.</summary>
    public static string UpdatesDirectory => Path.Combine(ResolvedDataDirectory, "updates");

    private static string ResolveDataDirectory()
    {
        var custom = Environment.GetEnvironmentVariable("JORUVO_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(custom))
        {
            try
            {
                return Path.GetFullPath(custom.Trim());
            }
            catch
            {
                // Fall back to the per-user directory when the override is malformed.
            }
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Joruvo");
    }
}
