using Joruvo.Core.Dependencies;

namespace Joruvo.Core.Tests;

public sealed class DependencySourceTests
{
    [Fact]
    public void AutoPlan_TriesCnbThenDomesticMirrorsThenOfficial()
    {
        var plan = DependencySources.CreatePlan(DependencySourceMode.Auto);
        var proxies = DependencySources.DomesticGitHubProxies;

        Assert.Equal(proxies.Count + 2, plan.GitHub.Count);

        var cnb = plan.GitHub[0];
        Assert.Equal("CNB 镜像", cnb.Name);
        Assert.Equal(DependencySources.CnbScrcpyServerUri, cnb.ScrcpyServer);
        Assert.Equal(DependencySources.CnbFfmpegArchiveUri, cnb.FfmpegArchive);
        Assert.Equal(DependencySources.CnbFfmpegChecksumsUri, cnb.FfmpegChecksums);
        Assert.Contains(DependencySources.CnbMirrorTag, cnb.ScrcpyServer.AbsoluteUri);
        Assert.EndsWith("/scrcpy-server.jar", cnb.ScrcpyServer.AbsoluteUri);

        Assert.Equal(proxies[0].Host, plan.GitHub[1].Name);
        Assert.Equal(
            proxies[0].AbsoluteUri + DependencySources.ScrcpyServerUri.AbsoluteUri,
            plan.GitHub[1].ScrcpyServer.AbsoluteUri);
        Assert.Equal(
            proxies[0].AbsoluteUri + DependencySources.FfmpegArchiveUri.AbsoluteUri,
            plan.GitHub[1].FfmpegArchive.AbsoluteUri);
        Assert.Equal(
            proxies[0].AbsoluteUri + DependencySources.FfmpegChecksumsUri.AbsoluteUri,
            plan.GitHub[1].FfmpegChecksums.AbsoluteUri);

        var official = plan.GitHub[^1];
        Assert.Equal("官方源", official.Name);
        Assert.Equal(DependencySources.ScrcpyServerUri, official.ScrcpyServer);
        Assert.Equal(DependencySources.FfmpegArchiveUri, official.FfmpegArchive);
        Assert.Equal(DependencySources.FfmpegChecksumsUri, official.FfmpegChecksums);

        Assert.Equal(2, plan.Android.Count);
        var domesticAndroid = plan.Android[0];
        Assert.Equal("腾讯云镜像", domesticAndroid.Name);
        Assert.Equal(
            "https://mirrors.cloud.tencent.com/AndroidSDK/repository2-1.xml",
            domesticAndroid.RepositoryIndex.AbsoluteUri);
        Assert.Equal(
            "https://mirrors.cloud.tencent.com/AndroidSDK/platform-tools-latest-windows.zip",
            domesticAndroid.PlatformToolsLatest.AbsoluteUri);
        Assert.Equal(DependencySources.AndroidRepositoryUri, plan.Android[^1].RepositoryIndex);
        Assert.Equal(DependencySources.AndroidRepositoryBaseUri, plan.Android[^1].RepositoryBase);
    }

    [Fact]
    public void OfficialPlan_ContainsOnlyOfficialEndpoints()
    {
        var plan = DependencySources.CreatePlan(DependencySourceMode.Official);

        var github = Assert.Single(plan.GitHub);
        Assert.Equal("官方源", github.Name);
        Assert.Equal(DependencySources.ScrcpyServerUri, github.ScrcpyServer);
        Assert.Equal(DependencySources.FfmpegArchiveUri, github.FfmpegArchive);
        Assert.Equal(DependencySources.FfmpegChecksumsUri, github.FfmpegChecksums);

        var android = Assert.Single(plan.Android);
        Assert.Equal("官方源", android.Name);
        Assert.Equal(DependencySources.AndroidRepositoryUri, android.RepositoryIndex);
        Assert.Equal(DependencySources.AndroidRepositoryBaseUri, android.RepositoryBase);
        Assert.Equal(DependencySources.AndroidPlatformToolsLatestUri, android.PlatformToolsLatest);
    }

    [Theory]
    [InlineData("auto", DependencySourceMode.Auto)]
    [InlineData("AUTO", DependencySourceMode.Auto)]
    [InlineData("cn", DependencySourceMode.Auto)]
    [InlineData("domestic", DependencySourceMode.Auto)]
    [InlineData("official", DependencySourceMode.Official)]
    [InlineData(" google ", DependencySourceMode.Official)]
    public void TryParse_MapsKnownNames(string value, DependencySourceMode expected)
    {
        Assert.True(DependencySourceModes.TryParse(value, out var mode));
        Assert.Equal(expected, mode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("mirror")]
    [InlineData(null)]
    public void TryParse_RejectsUnknownNames(string? value)
    {
        Assert.False(DependencySourceModes.TryParse(value, out _));
    }

    [Fact]
    public void Describe_NamesBothModes()
    {
        Assert.Contains("国内", DependencySourceModes.Describe(DependencySourceMode.Auto));
        Assert.Equal("官方源", DependencySourceModes.Describe(DependencySourceMode.Official));
    }
}
