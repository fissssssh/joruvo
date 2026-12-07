using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace Joruvo.Core.Dependencies;

/// <summary>File downloaded to a staging path, with both hashes computed while streaming.</summary>
public sealed record DownloadedFile(string Path, string Sha256, string Sha1, long Size);

/// <summary>
/// Streaming HTTP downloader with progress reporting, exponential-backoff retries for transient
/// failures, and SHA-256/SHA-1 computed in the same pass (no second read of an 80 MB archive).
/// </summary>
public sealed class HttpDownloader
{
    private const int BufferSize = 81920;
    private const int MaxAttempts = 3;

    private readonly HttpClient _http;

    public HttpDownloader(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<DownloadedFile> DownloadAsync(
        DependencyKind kind,
        Uri uri,
        string destinationPath,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        Exception? lastError = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (attempt > 1)
            {
                var delay = TimeSpan.FromSeconds(attempt);
                progress?.Report(new DependencyProgress(
                    kind,
                    DependencyPhase.Preparing,
                    $"第 {attempt}/{MaxAttempts} 次重试，{delay.TotalSeconds:0} 秒后继续"));
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                return await DownloadOnceAsync(kind, uri, destinationPath, progress, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // HttpClient timeout: retryable.
                lastError = new TimeoutException($"request timed out: {uri}");
            }
            catch (HttpRequestException ex) when (attempt < MaxAttempts && IsTransient(ex))
            {
                lastError = ex;
            }
            catch (IOException ex) when (attempt < MaxAttempts)
            {
                lastError = ex;
            }
        }

        throw new DependencyException(
            $"下载失败：{uri}" + (lastError is null ? string.Empty : $"（{lastError.Message}）"),
            lastError ?? new InvalidOperationException("download failed"));
    }

    private async Task<DownloadedFile> DownloadOnceAsync(
        DependencyKind kind,
        Uri uri,
        string destinationPath,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}",
                null,
                response.StatusCode);
        }

        var total = response.Content.Headers.ContentLength;
        progress?.Report(new DependencyProgress(kind, DependencyPhase.Downloading, null, 0, total));

        await using var output = new FileStream(
            destinationPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            BufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);

        await using var input = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);

        var buffer = new byte[BufferSize];
        long received = 0;
        var lastReport = Stopwatch.GetTimestamp();

        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            sha256.AppendData(buffer, 0, read);
            sha1.AppendData(buffer, 0, read);
            received += read;

            var now = Stopwatch.GetTimestamp();
            if (Stopwatch.GetElapsedTime(lastReport, now) >= TimeSpan.FromMilliseconds(150))
            {
                lastReport = now;
                progress?.Report(new DependencyProgress(kind, DependencyPhase.Downloading, null, received, total));
            }
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        progress?.Report(new DependencyProgress(kind, DependencyPhase.Downloading, null, received, total ?? received));

        return new DownloadedFile(
            destinationPath,
            Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant(),
            Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant(),
            received);
    }

    /// <summary>True when retrying the same URL may succeed (network error, timeout, 408/429/5xx).</summary>
    internal static bool IsTransient(HttpRequestException exception)
    {
        if (exception.StatusCode is not { } status)
        {
            return true;
        }

        return status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests ||
               (int)status >= 500;
    }
}

/// <summary>HttpClient defaults tuned for large one-shot downloads through user proxies.</summary>
public static class DependencyHttp
{
    public static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AutomaticDecompression = DecompressionMethods.None,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 10,
            DefaultProxyCredentials = CredentialCache.DefaultCredentials,
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromMinutes(30),
        };

        client.DefaultRequestHeaders.UserAgent.ParseAdd("Joruvo/0.6 (dependency-bootstrap)");
        return client;
    }
}
