using System.IO;
using System.Text.Json;

namespace Joruvo.App;

/// <summary>Per-user settings file (%LOCALAPPDATA%\Joruvo\settings.json).</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public string? AdbPath { get; set; }

    public string? LastWirelessAddress { get; set; }

    public string? LastDeviceSerial { get; set; }

    /// <summary>scrcpy/video options applied to the next mirror session.</summary>
    public MirrorSettings Mirror { get; set; } = new();

    public static string FilePath => AppPaths.SettingsFile;

    public static AppSettings Load()
    {
        AppSettings? settings = null;
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            }
        }
        catch
        {
            // Corrupt or unreadable settings are not fatal.
        }

        settings ??= new AppSettings();
        settings.Mirror ??= new MirrorSettings();
        settings.Mirror.Normalize();
        return settings;
    }

    public bool Save()
    {
        try
        {
            Mirror ??= new MirrorSettings();
            Mirror.Normalize();

            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
            return true;
        }
        catch
        {
            // Settings are best effort.
            return false;
        }
    }
}
