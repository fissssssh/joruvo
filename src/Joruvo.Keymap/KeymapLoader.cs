namespace Joruvo.Keymap;

/// <summary>Loads one keymap file through parse + compile and keeps both stages' issues.</summary>
public static class KeymapLoader
{
    public static KeymapFileResult LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var parsed = KeymapParser.ParseFile(path);
        return Finish(path, parsed);
    }

    public static KeymapFileResult LoadJson(string json, string source = "<memory>")
    {
        var parsed = KeymapParser.Parse(json, source);
        return Finish(source, parsed);
    }

    private static KeymapFileResult Finish(string source, KeymapParseResult parsed)
    {
        if (parsed.Profile is null)
        {
            return new KeymapFileResult
            {
                FilePath = source,
                Issues = parsed.Issues,
            };
        }

        var compiled = KeymapCompiler.Compile(parsed.Profile, source);
        return new KeymapFileResult
        {
            FilePath = source,
            Profile = parsed.Profile,
            Compiled = compiled.Profile,
            Issues = [.. parsed.Issues, .. compiled.Issues],
        };
    }
}
