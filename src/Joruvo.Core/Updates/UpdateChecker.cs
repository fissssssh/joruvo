using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace Joruvo.Core.Updates;

/// <summary>
/// Reads the latest stable GitHub release and compares it with the running version. Only the release
/// metadata is requested; nothing about the device, settings or usage is sent. Network, HTTP and
/// format failures are reported as <see cref="UpdateCheckStatus.Failed"/> so the caller can decide
/// whether to surface them (automatic checks stay silent, manual checks explain the failure).
/// </summary>
public sealed class UpdateChecker
{
    public static readonly Uri DefaultReleaseApi =
        new("https://api.github.com/repos/fissssssh/joruvo/releases/latest");

    public static readonly Uri DefaultReleasePage =
        new("https://github.com/fissssssh/joruvo/releases/latest");

    private const int MaxResponseBytes = 1024 * 1024;

    private readonly HttpClient _http;
    private readonly Uri _endpoint;

    public UpdateChecker(HttpClient http, Uri? endpoint = null)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _endpoint = endpoint ?? DefaultReleaseApi;
        if (!_endpoint.IsAbsoluteUri ||
            (_endpoint.Scheme != Uri.UriSchemeHttps && _endpoint.Scheme != Uri.UriSchemeHttp))
        {
            throw new ArgumentException("The update endpoint must be an absolute HTTP(S) URI.", nameof(endpoint));
        }
    }

    public async Task<UpdateCheckResult> CheckAsync(
        JoruvoVersion currentVersion,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _endpoint);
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

            return Parse(currentVersion, payload);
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

    private static UpdateCheckResult Parse(JoruvoVersion currentVersion, byte[] payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload, new JsonDocumentOptions { MaxDepth = 8 });
            var root = document.RootElement;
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

            if (releaseVersion <= currentVersion)
            {
                return UpdateCheckResult.UpToDate(currentVersion);
            }

            var title = GetString(root, "name");
            if (string.IsNullOrWhiteSpace(title))
            {
                title = $"Joruvo {releaseVersion}";
            }

            var body = GetString(root, "body");
            var (severity, minimumVersion, notes) = UpdateMarker.Parse(body, releaseVersion);
            notes = UpdateNotesFormatter.ToDisplayText(notes);
            var publishedAt = ParseDate(GetString(root, "published_at"));
            var release = new UpdateRelease(
                releaseVersion,
                title.Trim(),
                notes,
                ResolveReleasePage(GetString(root, "html_url")),
                publishedAt,
                severity,
                minimumVersion,
                ResolveInstaller(root));

            return UpdateCheckResult.Available(currentVersion, release);
        }
        catch (JsonException)
        {
            return InvalidPayload(currentVersion);
        }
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
