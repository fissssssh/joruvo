using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Joruvo.Core.Updates;

namespace Joruvo.Core.Tests;

public sealed class UpdateTests
{
    private static readonly Uri Endpoint = new("https://example.test/latest");

    private static readonly Uri NightlyEndpoint = new("https://example.test/releases?per_page=20");

    [Theory]
    [InlineData("0.6.2", 0, 6, 2, 0, null)]
    [InlineData("v0.6.2", 0, 6, 2, 0, null)]
    [InlineData("V0.6.2", 0, 6, 2, 0, null)]
    [InlineData("0.6", 0, 6, 0, 0, null)]
    [InlineData("0.6.2.7", 0, 6, 2, 7, null)]
    [InlineData("0.6.2-beta.1", 0, 6, 2, 0, "beta.1")]
    [InlineData("0.7.2-nightly.20261210.6", 0, 7, 2, 0, "nightly.20261210.6")]
    [InlineData("0.7.2-nightly.20261210.6+9e9c994", 0, 7, 2, 0, "nightly.20261210.6")]
    [InlineData("0.6.2+abcdef", 0, 6, 2, 0, null)]
    [InlineData("  v1.2.3  ", 1, 2, 3, 0, null)]
    public void Version_ParsesCommonForms(
        string text,
        int major,
        int minor,
        int patch,
        int revision,
        string? preRelease)
    {
        Assert.True(JoruvoVersion.TryParse(text, out var version));
        Assert.Equal(new JoruvoVersion(major, minor, patch, revision, preRelease), version);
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
    public void Version_SortsPreReleaseBelowStable()
    {
        var nightly = JoruvoVersion.Parse("0.7.2-nightly.20261210.6");

        Assert.True(nightly < JoruvoVersion.Parse("0.7.2"));
        Assert.True(nightly > JoruvoVersion.Parse("0.7.1"));
        Assert.True(nightly > JoruvoVersion.Parse("0.7.2-nightly.20261210.5"));
        Assert.True(nightly < JoruvoVersion.Parse("0.7.2-nightly.20261210.10"));
        Assert.Equal("0.7.2-nightly.20261210.6", nightly.ToString());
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
    public async Task Checker_OffersStableReleaseToNightlyPreview()
    {
        var result = await CheckAsync(
            ReleaseJson("v0.7.2"),
            current: "0.7.2-nightly.20261210.6");

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal(JoruvoVersion.Parse("0.7.2"), result.Release!.Version);
        Assert.Equal("0.7.2-nightly.20261210.6", result.CurrentVersion.ToString());
    }

    [Fact]
    public async Task Checker_ReportsUpToDateForStableBelowNightlyBase()
    {
        var result = await CheckAsync(
            ReleaseJson("v0.7.1"),
            current: "0.7.2-nightly.20261210.6");

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.Null(result.Release);
    }

    [Fact]
    public async Task NightlyChannel_OffersNewestNightlyBuild()
    {
        var json = ReleaseListJson(
            ReleaseJson("nightly-0.7.2-nightly.20261210.6"),
            ReleaseJson("nightly-0.7.2-nightly.20261211.7"),
            ReleaseJson("nightly-0.7.2-nightly.20261212.8"));

        var result = await CheckAsync(
            json,
            current: "0.7.2-nightly.20261211.7",
            channel: UpdateChannel.Nightly);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal("0.7.2-nightly.20261212.8", result.Release!.Version.ToString());
        Assert.Equal("Joruvo 0.7.2-nightly.20261212.8", result.Release.Title);
    }

    [Fact]
    public async Task NightlyChannel_IgnoresLegacyTagsWithoutVersion()
    {
        var json = ReleaseListJson(
            ReleaseJson("nightly-20261214-123-1", title: "Joruvo 0.7.3-nightly.20261214.123"),
            ReleaseJson("nightly-0.7.3-nightly.20261213.9"));

        var result = await CheckAsync(
            json,
            current: "0.7.3-nightly.20261213.9",
            channel: UpdateChannel.Nightly);

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.Null(result.Release);
    }

    [Fact]
    public async Task NightlyChannel_OffersNewerStableRelease()
    {
        var json = ReleaseListJson(
            ReleaseJson("v0.7.1"),
            ReleaseJson("v0.7.2"),
            ReleaseJson("nightly-0.7.2-nightly.20261210.6"));

        var result = await CheckAsync(
            json,
            current: "0.7.2-nightly.20261210.6",
            channel: UpdateChannel.Nightly);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal(JoruvoVersion.Parse("0.7.2"), result.Release!.Version);
    }

    [Fact]
    public async Task NightlyChannel_ReportsUpToDateWhenOnlyOlderBuildsExist()
    {
        var json = ReleaseListJson(
            ReleaseJson("v0.7.1"),
            ReleaseJson("nightly-0.7.2-nightly.20261210.5"));

        var result = await CheckAsync(
            json,
            current: "0.7.2-nightly.20261210.6",
            channel: UpdateChannel.Nightly);

        Assert.Equal(UpdateCheckStatus.UpToDate, result.Status);
        Assert.Null(result.Release);
    }

    [Fact]
    public async Task NightlyChannel_IgnoresDraftsAndUnversionedEntries()
    {
        var json = ReleaseListJson(
            """{"tag_name":"nightly-0.9.0-nightly.20270101.1","draft":true}""",
            """{"name":"没有标签的分条"}""",
            ReleaseJson("nightly-0.7.3-nightly.20261215.1"));

        var result = await CheckAsync(
            json,
            current: "0.7.2",
            channel: UpdateChannel.Nightly);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal("0.7.3-nightly.20261215.1", result.Release!.Version.ToString());
    }

    [Fact]
    public async Task NightlyChannel_RejectsNonArrayPayload()
    {
        var result = await CheckAsync(
            ReleaseJson("v0.7.3"),
            channel: UpdateChannel.Nightly);

        Assert.Equal(UpdateCheckStatus.Failed, result.Status);
        Assert.Contains("格式", result.Error);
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

    [Fact]
    public async Task Checker_FormatsMarkdownNotesForDisplay()
    {
        var body = """
            ## 0.7.0 更新
            - **修复** 重连
            | 文件 | 大小 |
            | --- | ---: |
            | `app.zip` | 1 MB |
            详情见 [文档](https://example.test/doc)。
            """;

        var result = await CheckAsync(ReleaseJson("v0.7.0", body));
        var notes = result.Release!.Notes;

        Assert.DoesNotContain("##", notes);
        Assert.DoesNotContain("**", notes);
        Assert.DoesNotContain("|", notes);
        Assert.DoesNotContain("`", notes);
        Assert.Contains("0.7.0 更新", notes);
        Assert.Contains("• 修复 重连", notes);
        Assert.Contains("文件 · 大小", notes);
        Assert.Contains("app.zip · 1 MB", notes);
        Assert.Contains("详情见 文档。", notes);
    }

    [Fact]
    public async Task Checker_ParsesSetupInstallerAsset()
    {
        var result = await CheckAsync(ReleaseJson("v0.7.0"));

        var installer = result.Release?.Installer;
        Assert.NotNull(installer);
        Assert.Equal("Joruvo-0.7.0-setup.exe", installer.Name);
        Assert.Equal(new Uri("https://example.test/downloads/Joruvo-0.7.0-setup.exe"), installer.DownloadUrl);
        Assert.Equal(46_445_732, installer.Size);
        Assert.Equal(new string('a', 64), installer.Sha256);
    }

    [Fact]
    public async Task Checker_IgnoresInstallerWithoutSha256Digest()
    {
        var result = await CheckAsync(ReleaseJson("v0.7.0", installerDigest: string.Empty));

        Assert.Null(result.Release?.Installer);
    }

    [Fact]
    public async Task Checker_IgnoresAssetsThatAreNotSetupExecutables()
    {
        var result = await CheckAsync(ReleaseJson("v0.7.0", installerName: "Joruvo-0.7.0-win-x64.zip"));

        Assert.Null(result.Release?.Installer);
    }

    [Fact]
    public async Task Downloader_SavesAndVerifiesAsset()
    {
        var data = new byte[128 * 1024];
        new Random(7).NextBytes(data);
        var hash = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        var uri = new Uri("https://example.test/downloads/Joruvo-0.7.0-setup.exe");
        var asset = new UpdateAsset("Joruvo-0.7.0-setup.exe", uri, data.Length, hash);
        var directory = CreateTempDirectory();
        var destination = Path.Combine(directory, "setup.exe");
        try
        {
            using var http = new HttpClient(new StubHttpMessageHandler().Add(uri, data));
            var progress = new RecordingUpdateProgress();

            var downloaded = await new UpdateDownloader(http)
                .DownloadAsync(asset, destination, progress, CancellationToken.None);

            Assert.Equal(destination, downloaded.Path);
            Assert.Equal(hash, downloaded.Sha256);
            Assert.Equal(data.Length, downloaded.Size);
            Assert.Equal(data, await File.ReadAllBytesAsync(destination));
            Assert.NotEmpty(progress.Values);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Downloader_RejectsChecksumMismatchAndDeletesPartialFile()
    {
        var data = new byte[4096];
        new Random(9).NextBytes(data);
        var uri = new Uri("https://example.test/downloads/Joruvo-0.7.0-setup.exe");
        var asset = new UpdateAsset("Joruvo-0.7.0-setup.exe", uri, data.Length, new string('0', 64));
        var directory = CreateTempDirectory();
        var destination = Path.Combine(directory, "setup.exe");
        try
        {
            using var http = new HttpClient(new StubHttpMessageHandler().Add(uri, data));

            var error = await Assert.ThrowsAsync<UpdateDownloadException>(() => new UpdateDownloader(http)
                .DownloadAsync(asset, destination, progress: null, CancellationToken.None));

            Assert.Contains("SHA-256", error.Message);
            Assert.False(File.Exists(destination));
            Assert.Empty(Directory.GetFiles(directory));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTempDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "joruvo-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static async Task<UpdateCheckResult> CheckAsync(
        string json,
        HttpStatusCode? status = null,
        string current = "0.6.2",
        UpdateChannel channel = UpdateChannel.Stable)
    {
        using var http = status is { } code
            ? new HttpClient(new FixedStatusHandler(code))
            : new HttpClient(new StubHttpMessageHandler()
                .AddText(Endpoint, json)
                .AddText(NightlyEndpoint, json));
        var checker = new UpdateChecker(http, Endpoint, NightlyEndpoint);
        return await checker.CheckAsync(JoruvoVersion.Parse(current), channel);
    }

    private static string ReleaseListJson(params string[] releases)
    {
        return "[" + string.Join(",", releases) + "]";
    }

    private static string ReleaseJson(
        string tag,
        string body = "",
        bool prerelease = false,
        string? htmlUrl = null,
        string installerName = "Joruvo-0.7.0-setup.exe",
        string installerDigest = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
        string? title = null)
    {
        var isNightly = tag.StartsWith("nightly-", StringComparison.OrdinalIgnoreCase);
        var version = isNightly ? tag["nightly-".Length..] : tag.TrimStart('v', 'V');
        return JsonSerializer.Serialize(new
        {
            tag_name = tag,
            name = title ?? "Joruvo " + version,
            body,
            html_url = htmlUrl ?? "https://github.com/fissssssh/joruvo/releases/tag/" + tag,
            published_at = "2026-12-01T08:00:00Z",
            prerelease = prerelease || isNightly,
            draft = false,
            assets = new[]
            {
                new
                {
                    name = installerName,
                    browser_download_url = "https://example.test/downloads/" + installerName,
                    size = 46_445_732,
                    digest = installerDigest,
                },
                new
                {
                    name = "Joruvo-0.7.0-win-x64.zip",
                    browser_download_url = "https://example.test/downloads/Joruvo-0.7.0-win-x64.zip",
                    size = 61_058_358,
                    digest = "sha256:" + new string('b', 64),
                },
            },
        });
    }

    private sealed class RecordingUpdateProgress : IProgress<UpdateDownloadProgress>
    {
        public System.Collections.Concurrent.ConcurrentQueue<UpdateDownloadProgress> Values { get; } = new();

        public void Report(UpdateDownloadProgress value) => Values.Enqueue(value);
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
