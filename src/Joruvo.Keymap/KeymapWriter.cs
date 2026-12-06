using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Joruvo.Keymap;

/// <summary>Result of serializing or saving a profile file.</summary>
public sealed class KeymapWriteResult
{
    public string? FilePath { get; init; }

    public string? Json { get; init; }

    public IReadOnlyList<KeymapIssue> Issues { get; init; } = [];

    public bool Success => Json is not null &&
                           Issues.All(issue => issue.Severity != KeymapIssueSeverity.Error);

    public static KeymapWriteResult Failed(string? path, params KeymapIssue[] issues) => new()
    {
        FilePath = path,
        Issues = issues,
    };
}

/// <summary>
/// Serializes a <see cref="KeymapProfile"/> back to schema JSON and saves it atomically. Saving only
/// happens after the document compiles, so the hot-reload watcher can never pick up a half-written
/// or semantically invalid file (the editor shows the compile issues instead).
/// </summary>
public static class KeymapWriter
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    /// <summary>Writes indented UTF-8 JSON (no BOM) with null properties omitted.</summary>
    public static string Serialize(KeymapProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        // Keep null collections out of the file; an empty bindings array is meaningful and is kept.
        var snapshot = new KeymapProfile
        {
            Version = profile.Version,
            Name = profile.Name ?? string.Empty,
            Match = profile.Match,
            Priority = profile.Priority,
            Canvas = profile.Canvas,
            SwitchKey = profile.SwitchKey,
            Description = profile.Description,
            RandomOffset = profile.RandomOffset,
            RandomOffsetPixels = profile.RandomOffsetPixels,
            Mouse = profile.Mouse,
            Bindings = profile.Bindings ?? [],
        };

        return JsonSerializer.Serialize(snapshot, Options);
    }

    /// <summary>Serializes and compiles the profile; errors are returned without touching the disk.</summary>
    public static KeymapWriteResult Validate(KeymapProfile profile, string source = "<memory>")
    {
        try
        {
            var json = Serialize(profile);
            var result = KeymapLoader.LoadJson(json, source);
            return new KeymapWriteResult
            {
                FilePath = source,
                Json = result.IsValid ? json : null,
                Issues = result.Issues,
            };
        }
        catch (Exception ex)
        {
            return KeymapWriteResult.Failed(
                source,
                new KeymapIssue(KeymapIssueSeverity.Error, source, string.Empty, "无法序列化配置：" + ex.Message));
        }
    }

    /// <summary>
    /// Saves an atomically replaced UTF-8 file. Invalid profiles are rejected and the existing file
    /// is left untouched.
    /// </summary>
    public static KeymapWriteResult SaveFile(KeymapProfile profile, string path)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var fullPath = Path.GetFullPath(path);
        var validation = Validate(profile, fullPath);
        if (!validation.Success || validation.Json is null)
        {
            return new KeymapWriteResult
            {
                FilePath = fullPath,
                Issues = validation.Issues,
            };
        }

        string? temp = null;
        try
        {
            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            temp = Path.Combine(
                directory ?? ".",
                Path.GetFileName(fullPath) + ".tmp-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(temp, validation.Json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(temp, fullPath, overwrite: true);
            temp = null;

            return new KeymapWriteResult
            {
                FilePath = fullPath,
                Json = validation.Json,
                Issues = validation.Issues,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return KeymapWriteResult.Failed(
                fullPath,
                new KeymapIssue(KeymapIssueSeverity.Error, fullPath, string.Empty, "无法写入文件：" + ex.Message));
        }
        finally
        {
            if (temp is not null)
            {
                try
                {
                    File.Delete(temp);
                }
                catch
                {
                    // Best-effort cleanup of the temporary file.
                }
            }
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(KeymapParser.Options)
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };
        return options;
    }
}
