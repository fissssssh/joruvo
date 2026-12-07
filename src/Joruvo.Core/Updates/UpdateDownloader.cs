using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;

namespace Joruvo.Core.Updates;

/// <summary>Bytes received so far and, when GitHub reports it, the expected total.</summary>
public sealed record UpdateDownloadProgress(long ReceivedBytes, long? TotalBytes);

public sealed record DownloadedUpdate(string Path, string Sha256, long Size);

/// <summary>
/// Streams one release asset to disk while computing SHA-256, then verifies it against the digest
/// published by GitHub. Partial files are removed on failure or cancellation. Transient network
/// errors are retried once; a checksum mismatch is never retried.
/// </summary>
public sealed class UpdateDownloader
{
    private const int BufferSize = 81920;
    private const int MaxAttempts = 2;
    private const long MaxAssetBytes = 512L * 1024 * 1024;

    private readonly HttpClient _http;

    public UpdateDownloader(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task<DownloadedUpdate> DownloadAsync(
        UpdateAsset asset,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        if (!asset.DownloadUrl.IsAbsoluteUri || asset.DownloadUrl.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException("The update asset must use an absolute HTTPS URL.", nameof(asset));
        }

        if (string.IsNullOrWhiteSpace(asset.Sha256))
        {
            throw new ArgumentException("The update asset has no SHA-256 digest.", nameof(asset));
        }

        Exception? lastError = null;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (attempt > 1)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
            }

            try
            {
                return await DownloadOnceAsync(asset, destinationPath, progress, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastError = new TimeoutException("request timed out");
            }
            catch (HttpRequestException ex)
            {
                lastError = ex;
            }
            catch (IOException ex)
            {
                lastError = ex;
            }
        }

        throw new UpdateDownloadException(
            "下载安装包失败：" + DescribeFailure(lastError) + "请检查网络后重试。",
            lastError);
    }

    private async Task<DownloadedUpdate> DownloadOnceAsync(
        UpdateAsset asset,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var partialPath = destinationPath + ".partial";
        using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUrl);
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

        var total = response.Content.Headers.ContentLength ??
                    (asset.Size > 0 ? asset.Size : (long?)null);
        if (total is > MaxAssetBytes)
        {
            throw new UpdateDownloadException("安装包体积异常，已中止下载。");
        }

        string hash;
        long received;
        try
        {
            await using var output = new FileStream(
                partialPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var input = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);

            var buffer = new byte[BufferSize];
            received = 0;
            var lastReport = Stopwatch.GetTimestamp();
            progress?.Report(new UpdateDownloadProgress(0, total));

            while (true)
            {
                var read = await input.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                received += read;
                if (received > MaxAssetBytes)
                {
                    throw new UpdateDownloadException("安装包体积异常，已中止下载。");
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                sha256.AppendData(buffer, 0, read);

                var now = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(lastReport, now) >= TimeSpan.FromMilliseconds(150))
                {
                    lastReport = now;
                    progress?.Report(new UpdateDownloadProgress(received, total));
                }
            }

            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            progress?.Report(new UpdateDownloadProgress(received, total ?? received));

            hash = Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant();
        }
        catch
        {
            TryDelete(partialPath);
            throw;
        }

        if (!string.Equals(hash, asset.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            TryDelete(partialPath);
            throw new UpdateDownloadException(
                "安装包校验失败：SHA-256 与发布信息不一致，已删除下载文件。");
        }

        try
        {
            File.Move(partialPath, destinationPath, overwrite: true);
        }
        catch
        {
            TryDelete(partialPath);
            throw;
        }

        return new DownloadedUpdate(destinationPath, hash, received);
    }

    private static string DescribeFailure(Exception? exception)
    {
        return exception switch
        {
            TimeoutException => "连接超时。",
            HttpRequestException { StatusCode: { } status } => $"GitHub 返回 HTTP {(int)status}。",
            HttpRequestException => "无法连接 GitHub。",
            IOException => "下载连接中断或无法写入文件。",
            _ => "网络错误。",
        };
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Leftover partial files are cleaned up by the next download attempt.
        }
    }
}
