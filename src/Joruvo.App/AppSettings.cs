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

    /// <summary>Device serials explicitly hidden from the device manager list.</summary>
    public List<string> HiddenDeviceSerials { get; set; } = [];

    /// <summary>scrcpy/video options applied to the next mirror session.</summary>
    public MirrorSettings Mirror { get; set; } = new();

    public static string FilePath => AppPaths.SettingsFile;

    public bool IsDeviceHidden(string serial)
    {
        if (string.IsNullOrWhiteSpace(serial) || HiddenDeviceSerials is null || HiddenDeviceSerials.Count == 0)
        {
            return false;
        }

        var trimmed = serial.Trim();
        return HiddenDeviceSerials.Contains(trimmed, StringComparer.Ordinal);
    }

    public bool HideDevice(string serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return false;
        }

        NormalizeHiddenDevices();
        var trimmed = serial.Trim();
        if (HiddenDeviceSerials.Contains(trimmed, StringComparer.Ordinal))
        {
            return false;
        }

        HiddenDeviceSerials.Add(trimmed);
        return true;
    }

    public bool UnhideDevice(string serial)
    {
        if (string.IsNullOrWhiteSpace(serial) || HiddenDeviceSerials is null || HiddenDeviceSerials.Count == 0)
        {
            return false;
        }

        var trimmed = serial.Trim();
        return HiddenDeviceSerials.RemoveAll(item => string.Equals(item, trimmed, StringComparison.Ordinal)) > 0;
    }

    public int RestoreHiddenDevices()
    {
        if (HiddenDeviceSerials is null || HiddenDeviceSerials.Count == 0)
        {
            return 0;
        }

        var count = HiddenDeviceSerials.Count;
        HiddenDeviceSerials.Clear();
        return count;
    }

    public void NormalizeHiddenDevices()
    {
        if (HiddenDeviceSerials is null)
        {
            HiddenDeviceSerials = [];
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<string>(HiddenDeviceSerials.Count);
        foreach (var entry in HiddenDeviceSerials)
        {
            var trimmed = entry?.Trim();
            if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
            {
                normalized.Add(trimmed);
            }
        }

        HiddenDeviceSerials = normalized;
    }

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
        settings.NormalizeHiddenDevices();
        return settings;
    }

    public bool Save()
    {
        try
        {
            Mirror ??= new MirrorSettings();
            Mirror.Normalize();
            NormalizeHiddenDevices();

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
