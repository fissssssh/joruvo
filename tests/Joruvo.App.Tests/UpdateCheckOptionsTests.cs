namespace Joruvo.App.Tests;

public sealed class UpdateCheckOptionsTests
{
    [Fact]
    public void NoUpdateCheck_IsParsed()
    {
        var options = AppOptions.Parse(["--no-update-check"]);

        Assert.True(options.NoUpdateCheck);
        Assert.False(options.NoDependencyDownload);
    }

    [Fact]
    public void NoUpdateCheck_DefaultsOff()
    {
        var options = AppOptions.Parse([]);

        Assert.False(options.NoUpdateCheck);
    }
}
