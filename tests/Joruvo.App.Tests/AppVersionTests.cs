using Joruvo.Core.Updates;

namespace Joruvo.App.Tests;

public sealed class AppVersionTests
{
    [Theory]
    [InlineData("0.7.1", "0.7.1")]
    [InlineData("0.7.1+498b946", "0.7.1")]
    [InlineData("0.7.1-nightly.20261208", "0.7.1-nightly.20261208")]
    [InlineData("0.7.2-nightly.20261208.42+498b946", "0.7.2-nightly.20261208.42")]
    [InlineData("0.7.1-nightly.20261208+498b946", "0.7.1-nightly.20261208")]
    [InlineData(" 0.7.1 ", "0.7.1")]
    public void FormatDisplay_KeepsPreReleaseAndDropsBuildMetadata(string informationalVersion, string expected)
    {
        Assert.Equal(expected, AppVersion.FormatDisplay(informationalVersion, new JoruvoVersion(0, 0, 0)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void FormatDisplay_FallsBackToParsedVersion(string? informationalVersion)
    {
        Assert.Equal("1.2.3", AppVersion.FormatDisplay(informationalVersion, new JoruvoVersion(1, 2, 3)));
    }
}
