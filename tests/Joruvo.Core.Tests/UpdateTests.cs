using System.Net;
using System.Net.Http;
using System.Text.Json;
using Joruvo.Core.Updates;

namespace Joruvo.Core.Tests;

public sealed class UpdateTests
{
    private static readonly Uri Endpoint = new("https://example.test/latest");

    [Theory]
    [InlineData("0.6.2", 0, 6, 2, 0)]
    [InlineData("v0.6.2", 0, 6, 2, 0)]
    [InlineData("V0.6.2", 0, 6, 2, 0)]
    [InlineData("0.6", 0, 6, 0, 0)]
    [InlineData("0.6.2.7", 0, 6, 2, 7)]
    [InlineData("0.6.2-beta.1", 0, 6, 2, 0)]
    [InlineData("0.6.2+abcdef", 0, 6, 2, 0)]
    [InlineData("  v1.2.3  ", 1, 2, 3, 0)]
    public void Version_ParsesCommonForms(string text, int major, int minor, int patch, int revision)
    {
        Assert.True(JoruvoVersion.TryParse(text, out var version));
        Assert.Equal(new JoruvoVersion(major, minor, patch, revision), version);
    }

    [Theory]
    [InlineData("")]
    [InlineData("v")]
    [InlineData("latest")]
    [InlineData("0.6.2.3.4")]
    [InlineData("0..2")]
    [InlineData("-1.2.3")]
    public void Version_RejectsInvalidText(string text)
    {
        Assert.False(JoruvoVersion.TryParse(text, out _));
    }

    [Fact]
    public void Version_ComparesNumerically()
    {
        Assert.True(JoruvoVersion.Parse("0.6.10") > JoruvoVersion.Parse("0.6.9"));
        Assert.True(JoruvoVersion.Parse("0.7.0") > JoruvoVersion.Parse("0.6.99"));
        Assert.True(JoruvoVersion.Parse("0.6.2.1") > JoruvoVersion.Parse("0.6.2"));
        Assert.True(JoruvoVersion.Parse("v0.6.2") <= JoruvoVersion.Parse("0.6.2.0"));
    }

    [Fact]
    public async Task Checker_ReportsMandatorySecurityUpdateAndStripsMarker()
    {
        var body = """
            修复设备重连问题。
            <!-- joruvo:update minimum=0.7.0 severity=security -->
            请尽快更新。
            """;

        var result = await CheckAsync(ReleaseJson("v0.7.0", body));

        Assert.Equal(UpdateCheckStatus.Mandatory, result.Status);
        Assert.True(result.HasUpdate);
        Assert.NotNull(result.Release);
        Assert.Equal(JoruvoVersion.Parse("0.7.0"), result.Release.Version);
        Assert.Equal(UpdateSeverity.Security, result.Release.Severity);
        Assert.Equal(JoruvoVersion.Parse("0.7.0"), result.Release.MinimumVersion);
        Assert.True(result.Release.IsMandatoryFor(JoruvoVersion.Parse("0.6.2")));
        Assert.False(result.Release.IsMandatoryFor(JoruvoVersion.Parse("0.7.0")));
        Assert.DoesNotContain("joruvo:update", result.Release.Notes, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("修复设备重连问题", result.Release.Notes);
        Assert.Contains("请尽快更新", result.Release.Notes);
    }

    [Fact]
    public async Task Checker_ReportsOptionalUpdateWithoutMarker()
    {
        var result = await CheckAsync(ReleaseJson("v0.6.3", "普通改进。"));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.NotNull(result.Release);
        Assert.Equal(UpdateSeverity.Normal, result.Release.Severity);
        Assert.Null(result.Release.MinimumVersion);
        Assert.Equal("普通改进。", result.Release.Notes);
    }

    [Fact]
    public async Task Checker_IgnoresMinimumAboveReleaseVersion()
    {
        var body = "<!-- joruvo:update minimum=0.8.0 severity=security -->";

        var result = await CheckAsync(ReleaseJson("v0.7.0", body));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.NotNull(result.Release);
        Assert.Null(result.Release.MinimumVersion);
        Assert.Equal(UpdateSeverity.Security, result.Release.Severity);
    }

    [Fact]
    public async Task Checker_IgnoresPrereleasePayload()
    {
        var result = await CheckAsync(ReleaseJson("v0.8.0", "preview", prerelease: true));

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.Null(result.Release);
    }

    [Fact]
    public async Task Checker_ReportsUpToDateForSameOrOlderRelease()
    {
        Assert.Equal(
            UpdateCheckStatus.UpToDate,
            (await CheckAsync(ReleaseJson("v0.6.2"))).Status);
        Assert.Equal(
            UpdateCheckStatus.UpToDate,
            (await CheckAsync(ReleaseJson("v0.6.1"))).Status);
    }

    [Fact]
    public async Task Checker_RejectsMalformedPayload()
    {
        var result = await CheckAsync("{ not json");

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains("格式", result.Error);
    }

    [Fact]
    public async Task Checker_RejectsMissingTag()
    {
        var result = await CheckAsync("""{"name":"Joruvo","body":""}""");

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
    }

    [Fact]
    public async Task Checker_ExplainsRateLimit()
    {
        var result = await CheckAsync("{}", status: HttpStatusCode.Forbidden);

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains("GitHub", result.Error);
        Assert.Contains("稍后再试", result.Error);
    }

    [Fact]
    public async Task Checker_FallsBackToDefaultReleasePageForUnsafeUrl()
    {
        var json = ReleaseJson("v0.7.0", htmlUrl: "file:///C:/tmp/release.html");

        var result = await CheckAsync(json);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal(UpdateChecker.DefaultReleasePage, result.Release!.ReleasePage);
    }

    [Fact]
    public async Task Checker_KeepsReleaseMetadata()
    {
        var result = await CheckAsync(ReleaseJson("v0.7.0", "说明", htmlUrl: "https://example.test/releases/v0.7.0"));

        Assert.NotNull(result.Release);
        Assert.Equal("Joruvo 0.7.0", result.Release.Title);
        Assert.Equal(new Uri("https://example.test/releases/v0.7.0"), result.Release.ReleasePage);
        Assert.NotNull(result.Release.PublishedAt);
    }

    private static async Task<UpdateCheckResult> CheckAsync(
        string json,
        HttpStatusCode? status = null,
        string current = "0.6.2")
    {
        using var http = status is { } code
            ? new HttpClient(new FixedStatusHandler(code))
            : new HttpClient(new StubHttpMessageHandler().AddText(Endpoint, json));
        var checker = new UpdateChecker(http, Endpoint);
        return await checker.CheckAsync(JoruvoVersion.Parse(current));
    }

    private static string ReleaseJson(
        string tag,
        string body = "",
        bool prerelease = false,
        string? htmlUrl = null)
    {
        var version = tag.TrimStart('v', 'V');
        return JsonSerializer.Serialize(new
        {
            tag_name = tag,
            name = "Joruvo " + version,
            body,
            html_url = htmlUrl ?? "https://github.com/fissssssh/joruvo/releases/tag/" + tag,
            published_at = "2026-12-01T08:00:00Z",
            prerelease,
            draft = false,
        });
    }

    private sealed class FixedStatusHandler(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
