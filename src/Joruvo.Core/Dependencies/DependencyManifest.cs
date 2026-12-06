using System.IO;
using System.Text.Json;

namespace Joruvo.Core.Dependencies;

/// <summary>A best-effort record of one installed dependency (used by status/diagnostics).</summary>
public sealed record DependencyInstallRecord(
    string Id,
    string Source,
    string? Version,
    string? Sha256,
    DateTimeOffset InstalledAtUtc);

/// <summary>
/// JSON bookkeeping next to the downloaded assets. It is deliberately advisory: presence is
/// always re-probed from the actual files, so a missing/corrupt manifest never breaks startup.
/// </summary>
public sealed class DependencyManifest
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public int Schema { get; set; } = 1;

    public Dictionary<string, DependencyInstallRecord> Dependencies { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public static DependencyManifest Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var manifest = JsonSerializer.Deserialize<DependencyManifest>(json, JsonOptions);
                if (manifest is not null)
                {
                    manifest.Dependencies ??= new(StringComparer.OrdinalIgnoreCase);
                    return manifest;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A broken manifest is not fatal; the files are the source of truth.
        }

        return new DependencyManifest();
    }

    public void Save(string path)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporary, path, overwrite: true);
    }
}
