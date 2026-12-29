using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Joruvo.Core.Dependencies;

namespace Joruvo.App;

/// <summary>Per-user settings file (%LOCALAPPDATA%\Joruvo\settings.json).</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public bool ShowDeviceBar { get; set; } = true;

    public string? AdbPath { get; set; }

    public string? LastWirelessAddress { get; set; }

    public string? LastDeviceSerial { get; set; }

    /// <summary>scrcpy/video options applied to the next mirror session.</summary>
    public MirrorSettings Mirror { get; set; } = new();

    /// <summary>Update-check preference and the last seen release.</summary>
    public UpdateSettings Update { get; set; } = new();

    /// <summary>Where missing runtime dependencies are downloaded from.</summary>
    public DependencySettings Dependencies { get; set; } = new();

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
        settings.Update ??= new UpdateSettings();
        settings.Dependencies ??= new DependencySettings();
        settings.Mirror.Normalize();
        settings.Update.Normalize();
        settings.Dependencies.Normalize();
        return settings;
    }

    public bool Save()
    {
        try
        {
            Mirror ??= new MirrorSettings();
            Update ??= new UpdateSettings();
            Dependencies ??= new DependencySettings();
            Mirror.Normalize();
            Update.Normalize();
            Dependencies.Normalize();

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
