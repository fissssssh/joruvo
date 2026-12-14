using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Joruvo.Core.Updates;

/// <summary>
/// Reads the newest release for the selected update channel and compares it with the running
/// version. The stable channel asks for the latest published release; the nightly channel reads the
/// recent release list because <c>/latest</c> never returns prereleases. Only release metadata is
/// requested; nothing about the device, settings or usage is sent. Network, HTTP and format failures
/// are reported as <see cref="UpdateCheckStatus.Failed"/> so the caller can decide whether to surface
/// them (automatic checks stay silent, manual checks explain the failure).
/// </summary>
public sealed class UpdateChecker
{
    public static readonly Uri DefaultReleaseApi =
        new("https://api.github.com/repos/fissssssh/joruvo/releases/latest");

    /// <summary>Nightly releases are prereleases, so the channel reads the list instead of <c>/latest</c>.</summary>
    public static readonly Uri DefaultNightlyReleasesApi =
        new("https://api.github.com/repos/fissssssh/joruvo/releases?per_page=20");

    public static readonly Uri DefaultReleasePage =
        new("https://github.com/fissssssh/joruvo/releases/latest");

    private const string NightlyTagPrefix = "nightly-";
    private const int MaxResponseBytes = 1024 * 1024;

    private readonly HttpClient _http;
    private readonly Uri _stableEndpoint;
    private readonly Uri _nightlyEndpoint;

    public UpdateChecker(HttpClient http, Uri? endpoint = null, Uri? nightlyEndpoint = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _stableEndpoint = ValidateEndpoint(endpoint ?? DefaultReleaseApi, nameof(endpoint));
        _nightlyEndpoint = ValidateEndpoint(nightlyEndpoint ?? DefaultNightlyReleasesApi, nameof(nightlyEndpoint));
    }

    public async Task<UpdateCheckResult> CheckAsync(
        JoruvoVersion currentVersion,
        UpdateChannel channel = UpdateChannel.Stable,
        CancellationToken cancellationToken = default)
    {
        var endpoint = channel == UpdateChannel.Nightly ? _nightlyEndpoint : _stableEndpoint;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            request.Headers.UserAgent.Clear();
            request.Headers.UserAgent.ParseAdd($"Joruvo/{currentVersion} (update-check)");

            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return UpdateCheckResult.Failed(currentVersion, DescribeHttpFailure(response.StatusCode));
            }

            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                return UpdateCheckResult.Failed(currentVersion, "更新信息过大，已中止检查。");
            }

            var payload = await ReadLimitedAsync(response.Content, cancellationToken).ConfigureAwait(false);
            if (payload is null)
            {
                return UpdateCheckResult.Failed(currentVersion, "更新信息过大，已中止检查。");
            }

            return Parse(currentVersion, payload, channel);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return UpdateCheckResult.Failed(currentVersion, "连接 GitHub 超时，请稍后重试。");
        }
        catch (HttpRequestException)
        {
            return UpdateCheckResult.Failed(currentVersion, "无法连接 GitHub，请检查网络或代理后重试。");
        }
        catch (IOException)
        {
            return UpdateCheckResult.Failed(currentVersion, "读取更新信息失败，请稍后重试。");
        }
    }

    private static Uri ValidateEndpoint(Uri endpoint, string parameterName)
    {
        if (!endpoint.IsAbsoluteUri ||
            (endpoint.Scheme != Uri.UriSchemeHttps && endpoint.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("The update endpoint must be an absolute HTTP(S) URI.", parameterName);
        }

        return endpoint;
    }

    private static UpdateCheckResult Parse(JoruvoVersion currentVersion, byte[] payload, UpdateChannel channel)
    {
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 8 });
            return channel == UpdateChannel.Nightly
                ? ParseNightlyReleases(currentVersion, document.RootElement)
                : ParseStableRelease(currentVersion, document.RootElement);
        }
        catch (JsonException)
        {
            return InvalidPayload(currentVersion);
        }
    }

    private static UpdateCheckResult ParseStableRelease(JoruvoVersion currentVersion, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return InvalidPayload(currentVersion);
        }

        // The "latest" endpoint normally excludes both, but a mistyped tag or a future API
        // change must not make every client prompt for an unfinished build.
        if (IsTrue(root, "draft") || IsTrue(root, "prerelease"))
        {
            return UpdateCheckResult.UpToDate(currentVersion);
        }

        var tag = GetString(root, "tag_name");
        if (!JoruvoVersion.TryParse(tag, out var releaseVersion))
        {
            return InvalidPayload(currentVersion);
        }

        return releaseVersion <= currentVersion
            ? UpdateCheckResult.UpToDate(currentVersion)
            : UpdateCheckResult.Available(currentVersion, CreateRelease(root, releaseVersion));
    }

    /// <summary>
    /// Picks the highest version from the recent release list. Stable releases are included so a
    /// nightly user is still offered the stable build that supersedes it; drafts and tags without an
    /// embedded version (older date-based nightly tags) are ignored.
    /// </summary>
    private static UpdateCheckResult ParseNightlyReleases(JoruvoVersion currentVersion, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            return InvalidPayload(currentVersion);
        }

        UpdateRelease? newest = null;
        foreach (var item in root.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || IsTrue(item, "draft"))
            {
                continue;
            }

            if (!TryParseReleaseVersion(GetString(item, "tag_name"), out var version) ||
                version <= currentVersion)
            {
                continue;
            }

            if (newest is null || version > newest.Version)
            {
                newest = CreateRelease(item, version);
            }
        }

        return newest is null
            ? UpdateCheckResult.UpToDate(currentVersion)
            : UpdateCheckResult.Available(currentVersion, newest);
    }

    /// <summary>
    /// Stable tags are <c>v&lt;version&gt;</c>; nightly tags are <c>nightly-&lt;version&gt;</c>. The
    /// three-part check keeps legacy date-based nightly tags from being read as huge version numbers.
    /// </summary>
    private static bool TryParseReleaseVersion(string? tag, out JoruvoVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(tag))
        {
            return false;
        }

        var value = tag.Trim();
        if (value.StartsWith(NightlyTagPrefix, StringComparison.OrdinalIgnoreCase))
        {
            value = value[NightlyTagPrefix.Length..];
        }

        var core = value;
        if (core.StartsWith('v') || core.StartsWith('V'))
        {
            core = core[1..];
        }

        var cut = core.IndexOfAny(['-', '+']);
        if (cut >= 0)
        {
            core = core[..cut];
        }

        if (core.Split('.').Length is not (3 or 4))
        {
            return false;
        }

        return JoruvoVersion.TryParse(value, out version);
    }

    private static UpdateRelease CreateRelease(JsonElement root, JoruvoVersion releaseVersion)
    {
        var title = GetString(root, "name");
        if (string.IsNullOrWhiteSpace(title))
        {
            title = $"Joruvo {releaseVersion}";
        }

        var body = GetString(root, "body");
        var (severity, minimumVersion, notes) = UpdateMarker.Parse(body, releaseVersion);
        notes = UpdateNotesFormatter.ToDisplayText(notes);
        return new UpdateRelease(
            releaseVersion,
            title.Trim(),
            notes,
            ResolveReleasePage(GetString(root, "html_url")),
            ParseDate(GetString(root, "published_at")),
            severity,
            minimumVersion,
            ResolveInstaller(root));
    }

    private static async Task<byte[]?> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];

        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > MaxResponseBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static string DescribeHttpFailure(HttpStatusCode status)
    {
        return status switch
        {
            HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests =>
                "GitHub 拒绝了更新请求（可能请求过多或被网络拦截），请稍后再试。",
            HttpStatusCode.NotFound => "尚未找到可用的发布版本。",
            _ => $"更新检查失败：GitHub 返回 HTTP {(int)status}。",
        };
    }

    private static UpdateCheckResult InvalidPayload(JoruvoVersion currentVersion)
    {
        return UpdateCheckResult.Failed(currentVersion, "更新信息格式不正确，请稍后再试。");
    }

    private static bool IsTrue(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    }

    private static string? GetString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static DateTimeOffset? ParseDate(string? value)
    {
        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;
    }

    private static Uri ResolveReleasePage(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) &&
            Uri.TryCreate(value, UriKind.Absolute, out var page) &&
            (page.Scheme == Uri.UriSchemeHttps || page.Scheme == Uri.UriSchemeHttp))
        {
            return page;
        }

        return DefaultReleasePage;
    }

    /// <summary>
    /// Picks the setup executable so the update window can offer a direct download. Only assets with
    /// an HTTPS URL and a SHA-256 digest are eligible; anything else falls back to the release page.
    /// </summary>
    private static UpdateAsset? ResolveInstaller(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var name = GetString(asset, "name");
            if (string.IsNullOrWhiteSpace(name) ||
                !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                !name.Contains("setup", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var digest = ParseSha256(GetString(asset, "digest"));
            if (digest is null ||
                !Uri.TryCreate(GetString(asset, "browser_download_url"), UriKind.Absolute, out var url) ||
                url.Scheme != Uri.UriSchemeHttps)
            {
                continue;
            }

            var size = asset.TryGetProperty("size", out var sizeElement) &&
                       sizeElement.TryGetInt64(out var parsedSize)
                ? parsedSize
                : 0;
            return new UpdateAsset(name, url, size, digest);
        }

        return null;
    }

    private static string? ParseSha256(string? digest)
    {
        const string prefix = "sha256:";
        if (string.IsNullOrWhiteSpace(digest) ||
            !digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var hex = digest[prefix.Length..].Trim();
        return hex.Length == 64 && hex.All(char.IsAsciiHexDigit)
            ? hex.ToLowerInvariant()
            : null;
    }
}
