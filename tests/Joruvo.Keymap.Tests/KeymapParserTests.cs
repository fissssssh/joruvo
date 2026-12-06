namespace Joruvo.Keymap.Tests;

public sealed class KeymapParserTests
{
    [Fact]
    public void PubgSample_CompilesWithoutErrors()
    {
        var result = KeymapLoader.LoadJson(KeymapSamples.Pubg);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Issues));
        Assert.Equal("和平精英（模板）", result.Compiled!.Name);
        Assert.Equal("com.tencent.tmgp.pubgmhd", result.Compiled.Package);
        Assert.Equal(5, result.Compiled.BindingCount);
        Assert.NotNull(result.Compiled.Mouse.Right?.Look);
        Assert.Equal(0, result.Compiled.LookPointer);
        Assert.Equal(10, result.Compiled.Priority);
        Assert.Contains("landscape", result.Compiled.Orientation);
    }

    [Fact]
    public void BadJson_ReportsLineAndColumn()
    {
        const string json = """
        {
          "version": 1,
          "name": "broken",
          "bindings": [
            { "key": "W", "type": "tap", "at": [0.1, 0.2] }
            { "key": "S", "type": "tap", "at": [0.1, 0.3] }
          ]
        }
        """;

        var result = KeymapParser.Parse(json, "broken.json");

        var issue = Assert.Single(result.Issues);
        Assert.Equal(KeymapIssueSeverity.Error, issue.Severity);
        Assert.True(issue.Line >= 2, "expected a line number, got " + issue);
        Assert.Contains("broken.json", issue.Source);
    }

    [Fact]
    public void UnknownProperty_IsRejected()
    {
        const string json = """
        {
          "version": 1,
          "name": "typo",
          "bindings": [
            { "key": "W", "type": "tap", "at": [0.1, 0.2], "durration": 50 }
          ]
        }
        """;

        var result = KeymapLoader.LoadJson(json);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Message.Contains("durration", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CommentsAndTrailingCommas_AreAccepted()
    {
        const string json = """
        {
          // hand-written profiles may contain comments
          "version": 1,
          "name": "commented",
          "bindings": [
            { "key": "F", "type": "tap", "at": [0.5, 0.5] },
          ],
        }
        """;

        var result = KeymapLoader.LoadJson(json);

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Issues));
    }

    [Fact]
    public void MissingName_UsesFileName()
    {
        var result = KeymapLoader.LoadJson("""{ "version": 1, "bindings": [] }""", "my-profile.json");

        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Issues));
        Assert.Equal("my-profile", result.Compiled!.Name);
        Assert.Contains(result.Issues, issue => issue.Severity == KeymapIssueSeverity.Warning);
    }

    [Fact]
    public void UnsupportedVersion_IsRejected()
    {
        var result = KeymapLoader.LoadJson("""{ "version": 2, "name": "future", "bindings": [] }""");

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, issue => issue.Path == "version");
    }
}
