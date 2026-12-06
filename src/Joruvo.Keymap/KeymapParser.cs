using System.Text.Json;

namespace Joruvo.Keymap;

/// <summary>Severity of a keymap load/compile problem.</summary>
public enum KeymapIssueSeverity
{
    Warning,
    Error,
}

/// <summary>
/// One actionable profile problem. <see cref="Path"/> is a JSON path such as
/// <c>bindings[3].at</c>; <see cref="Line"/> is set for JSON syntax errors (1-based).
/// </summary>
public sealed record KeymapIssue(
    KeymapIssueSeverity Severity,
    string Source,
    string Path,
    string Message,
    int Line = 0,
    int Column = 0)
{
    public override string ToString()
    {
        var location = Line > 0 ? $"{Source}({Line},{Column})" : Source;
        var where = string.IsNullOrEmpty(Path) ? location : $"{location} {Path}";
        var prefix = Severity == KeymapIssueSeverity.Error ? "error" : "warning";
        return $"{prefix}: {where}: {Message}";
    }
}

/// <summary>Result of parsing a profile JSON document.</summary>
public sealed class KeymapParseResult
{
    public KeymapProfile? Profile { get; init; }

    public IReadOnlyList<KeymapIssue> Issues { get; init; } = [];

    public bool Success => Profile is not null && !Issues.Any(issue => issue.Severity == KeymapIssueSeverity.Error);
}

/// <summary>Result of validating and compiling a parsed profile.</summary>
public sealed class KeymapCompileResult
{
    public CompiledProfile? Profile { get; init; }

    public IReadOnlyList<KeymapIssue> Issues { get; init; } = [];

    public bool Success => Profile is not null && !Issues.Any(issue => issue.Severity == KeymapIssueSeverity.Error);
}

/// <summary>A profile file after parsing and compilation. Invalid files stay visible in the UI but are not selectable.</summary>
public sealed class KeymapFileResult
{
    public required string FilePath { get; init; }

    public KeymapProfile? Profile { get; init; }

    public CompiledProfile? Compiled { get; init; }

    public IReadOnlyList<KeymapIssue> Issues { get; init; } = [];

    public bool IsValid => Compiled is not null &&
                          !Issues.Any(issue => issue.Severity == KeymapIssueSeverity.Error);

    public string DisplayName =>
        !string.IsNullOrWhiteSpace(Compiled?.Name) ? Compiled!.Name : System.IO.Path.GetFileNameWithoutExtension(FilePath);

    public static KeymapFileResult Failed(string filePath, string message) => new()
    {
        FilePath = filePath,
        Issues = [new KeymapIssue(KeymapIssueSeverity.Error, filePath, string.Empty, message)],
    };
}

/// <summary>Parses a keymap JSON file into the schema DTO. It does not validate semantics.</summary>
public static class KeymapParser
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
    };

    public static KeymapParseResult Parse(string json, string source = "<memory>")
    {
        try
        {
            var profile = JsonSerializer.Deserialize<KeymapProfile>(json, Options);
            if (profile is null)
            {
                return new KeymapParseResult
                {
                    Issues = [new KeymapIssue(KeymapIssueSeverity.Error, source, string.Empty, "JSON 根节点为空。")],
                };
            }

            return new KeymapParseResult { Profile = profile };
        }
        catch (JsonException ex)
        {
            var line = (int)(ex.LineNumber ?? 0) + 1;
            var column = (int)(ex.BytePositionInLine ?? 0) + 1;
            var message = string.IsNullOrWhiteSpace(ex.Message) ? "JSON 语法错误。" : ex.Message;
            return new KeymapParseResult
            {
                Issues = [new KeymapIssue(KeymapIssueSeverity.Error, source, ex.Path ?? string.Empty, message, line, column)],
            };
        }
        catch (Exception ex)
        {
            return new KeymapParseResult
            {
                Issues = [new KeymapIssue(KeymapIssueSeverity.Error, source, string.Empty, ex.Message)],
            };
        }
    }

    public static KeymapParseResult ParseFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return Parse(reader.ReadToEnd(), path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return new KeymapParseResult
            {
                Issues = [new KeymapIssue(KeymapIssueSeverity.Error, path, string.Empty, "无法读取文件：" + ex.Message)],
            };
        }
    }
}
