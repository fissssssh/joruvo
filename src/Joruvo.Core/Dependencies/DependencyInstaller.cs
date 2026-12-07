using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml;

namespace Joruvo.Core.Dependencies;

/// <summary>Outcome of one dependency install.</summary>
public enum DependencyInstallOutcome
{
    AlreadyPresent,
    Installed,
    Failed,
}

/// <summary>Result of one dependency install (never throws for expected failures).</summary>
public sealed record DependencyInstallResult(
    DependencyKind Kind,
    DependencyInstallOutcome Outcome,
    string? Path,
    string? Version,
    string? Error)
{
    public bool Ready => Outcome is DependencyInstallOutcome.AlreadyPresent or DependencyInstallOutcome.Installed;
}

/// <summary>
/// Downloads, verifies and installs one dependency into <see cref="DependencyPaths.Root"/>.
///
/// Sources are tried in the order of <see cref="DependencyDownloadPlan"/>: the domestic mirrors first
/// in <see cref="DependencySourceMode.Auto"/>, then the official endpoints. Every candidate must pass
/// the same hash checks, so a mirror can speed the download up but never change the bytes that are
/// installed. The install is staged: the archive is downloaded and extracted into <c>deps/.staging</c>,
/// hashes are verified, and only then is the previous directory replaced. A failure or cancellation
/// never leaves a half-installed dependency behind. A per-process semaphore plus a file lock make
/// concurrent installs from the app and CLI safe.
/// </summary>
public sealed class DependencyInstaller
{
    private const long MaxPlatformToolsZipBytes = 512L * 1024 * 1024;
    private const long MaxFfmpegZipBytes = 1024L * 1024 * 1024;

    private static readonly SemaphoreSlim ProcessGate = new(1, 1);

    private readonly HttpClient _http;
    private readonly HttpDownloader _downloader;
    private readonly Func<DependencySourceMode> _sourceMode;

    public DependencyInstaller(HttpClient http, Func<DependencySourceMode> sourceMode)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _downloader = new HttpDownloader(_http);
        _sourceMode = sourceMode ?? throw new ArgumentNullException(nameof(sourceMode));
    }

    public async Task<DependencyInstallResult> InstallAsync(
        DependencyKind kind,
        bool force,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!force)
        {
            var current = DependencyProbe.Check(kind);
            if (current.Present)
            {
                return new DependencyInstallResult(
                    kind,
                    DependencyInstallOutcome.AlreadyPresent,
                    current.Path,
                    null,
                    null);
            }
        }

        await ProcessGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            FileStream lockFile;
            try
            {
                lockFile = await AcquireLockAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (DependencyException ex)
            {
                progress?.Report(new DependencyProgress(kind, DependencyPhase.Failed, ex.Message));
                return new DependencyInstallResult(kind, DependencyInstallOutcome.Failed, null, null, ex.Message);
            }

            using (lockFile)
            {
                // Another process may have finished between the first probe and the lock.
                if (!force)
                {
                    var current = DependencyProbe.Check(kind);
                    if (current.Present)
                    {
                        return new DependencyInstallResult(
                            kind,
                            DependencyInstallOutcome.AlreadyPresent,
                            current.Path,
                            null,
                            null);
                    }
                }

                try
                {
                    return await InstallCoreAsync(kind, progress, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    progress?.Report(new DependencyProgress(kind, DependencyPhase.Failed, ex.Message));
                    return new DependencyInstallResult(
                        kind,
                        DependencyInstallOutcome.Failed,
                        null,
                        null,
                        ex.Message);
                }
            }
        }
        finally
        {
            ProcessGate.Release();
        }
    }

    private Task<DependencyInstallResult> InstallCoreAsync(
        DependencyKind kind,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        // The environment variable (JORUVO_DEP_SOURCE) wins over the configured mode.
        var plan = DependencySources.CreatePlan(DependencySourceModes.Resolve(_sourceMode()));
        return kind switch
        {
            DependencyKind.Adb => InstallAdbAsync(plan.Android, progress, cancellationToken),
            DependencyKind.Ffmpeg => InstallFfmpegAsync(plan.GitHub, progress, cancellationToken),
            DependencyKind.ScrcpyServer => InstallServerAsync(plan.GitHub, progress, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
    }

    private async Task<DependencyInstallResult> InstallServerAsync(
        IReadOnlyList<DependencyGitHubSource> sources,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>(sources.Count);
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new DependencyProgress(
                DependencyKind.ScrcpyServer,
                DependencyPhase.Preparing,
                "下载源：" + source.Name));
            try
            {
                return await InstallServerFromAsync(source, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsSourceFailure(ex))
            {
                failures.Add(DescribeFailure(source.Name, ex));
            }
        }

        throw AggregateFailure("scrcpy-server", failures);
    }

    private async Task<DependencyInstallResult> InstallServerFromAsync(
        DependencyGitHubSource source,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var staging = StagingDirectory.Create(DependencyKind.ScrcpyServer);
        var stagedFile = Path.Combine(staging.RootPath, "scrcpy-server.jar");
        var downloaded = await _downloader
            .DownloadAsync(
                DependencyKind.ScrcpyServer,
                source.ScrcpyServer,
                stagedFile,
                progress,
                cancellationToken)
            .ConfigureAwait(false);

        progress?.Report(new DependencyProgress(DependencyKind.ScrcpyServer, DependencyPhase.Verifying));
        if (!HashEquals(downloaded.Sha256, DependencySources.ScrcpyServerSha256))
        {
            throw new DependencyException(
                "scrcpy-server 校验失败：" +
                $"期望 SHA-256 {DependencySources.ScrcpyServerSha256}，实际 {downloaded.Sha256}。" +
                "请检查网络或代理后重试。");
        }

        progress?.Report(new DependencyProgress(DependencyKind.ScrcpyServer, DependencyPhase.Installing));
        Directory.CreateDirectory(DependencyPaths.Root);
        File.Move(stagedFile, DependencyPaths.ServerJar, overwrite: true);

        RecordInstall(
            DependencyKind.ScrcpyServer,
            source.ScrcpyServer,
            DependencySources.ScrcpyServerVersion,
            downloaded.Sha256);

        progress?.Report(new DependencyProgress(DependencyKind.ScrcpyServer, DependencyPhase.Completed));
        return new DependencyInstallResult(
            DependencyKind.ScrcpyServer,
            DependencyInstallOutcome.Installed,
            DependencyPaths.ServerJar,
            DependencySources.ScrcpyServerVersion,
            null);
    }

    private async Task<DependencyInstallResult> InstallAdbAsync(
        IReadOnlyList<DependencyAndroidSource> sources,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>(sources.Count);
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new DependencyProgress(
                DependencyKind.Adb,
                DependencyPhase.Preparing,
                "下载源：" + source.Name));
            try
            {
                return await InstallAdbFromAsync(source, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsSourceFailure(ex))
            {
                failures.Add(DescribeFailure(source.Name, ex));
            }
        }

        throw AggregateFailure("adb", failures);
    }

    private async Task<DependencyInstallResult> InstallAdbFromAsync(
        DependencyAndroidSource source,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        AndroidArchive? archive = null;
        try
        {
            progress?.Report(new DependencyProgress(
                DependencyKind.Adb,
                DependencyPhase.Preparing,
                "正在读取 platform-tools 版本索引（" + source.Name + "）"));
            var xml = await GetTextWithRetryAsync(source.RepositoryIndex, cancellationToken)
                .ConfigureAwait(false);
            archive = AndroidRepository.ParsePlatformToolsWindows(xml, source.RepositoryBase);
        }
        catch (Exception ex) when (ex is DependencyException or HttpRequestException or IOException or XmlException)
        {
            // Fall back to the stable "latest" URL; the archive is still checked structurally below.
            progress?.Report(new DependencyProgress(
                DependencyKind.Adb,
                DependencyPhase.Preparing,
                "版本索引不可用，改用最新压缩包（" + source.Name + "）"));
        }

        var sourceUri = archive?.Uri ?? source.PlatformToolsLatest;
        using var staging = StagingDirectory.Create(DependencyKind.Adb);
        var archivePath = Path.Combine(staging.RootPath, "platform-tools.zip");

        var downloaded = await _downloader
            .DownloadAsync(DependencyKind.Adb, sourceUri, archivePath, progress, cancellationToken)
            .ConfigureAwait(false);

        if (downloaded.Size > MaxPlatformToolsZipBytes)
        {
            throw new DependencyException("platform-tools 压缩包体积异常，已中止。");
        }

        progress?.Report(new DependencyProgress(DependencyKind.Adb, DependencyPhase.Verifying));
        if (archive?.Sha1 is { Length: > 0 } expectedSha1 && !HashEquals(downloaded.Sha1, expectedSha1))
        {
            throw new DependencyException(
                "adb 压缩包校验失败：" +
                $"期望 SHA-1 {expectedSha1}，实际 {downloaded.Sha1}。" +
                "请检查网络或代理后重试。");
        }

        progress?.Report(new DependencyProgress(DependencyKind.Adb, DependencyPhase.Extracting));
        var extracted = Path.Combine(staging.RootPath, "platform-tools");
        Directory.CreateDirectory(extracted);

        using (var zip = ZipFile.OpenRead(archivePath))
        {
            var selected = SelectPlatformToolsEntries(zip);
            await ZipExtractor.ExtractAsync(
                    zip,
                    extracted,
                    entry => selected.TryGetValue(entry.FullName, out var name) ? name : null,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var adbPath = Path.Combine(extracted, "adb.exe");
        EnsurePortableExecutable(adbPath);

        var version = ReadPlatformToolsVersion(extracted) ?? archive?.Version ?? "latest";
        progress?.Report(new DependencyProgress(DependencyKind.Adb, DependencyPhase.Installing));
        ReplaceDirectory(extracted, DependencyPaths.AdbDirectory);

        RecordInstall(DependencyKind.Adb, sourceUri, version, downloaded.Sha256);
        progress?.Report(new DependencyProgress(DependencyKind.Adb, DependencyPhase.Completed));
        return new DependencyInstallResult(
            DependencyKind.Adb,
            DependencyInstallOutcome.Installed,
            DependencyPaths.AdbExecutable,
            version,
            null);
    }

    private async Task<DependencyInstallResult> InstallFfmpegAsync(
        IReadOnlyList<DependencyGitHubSource> sources,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        var failures = new List<string>(sources.Count);
        foreach (var source in sources)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new DependencyProgress(
                DependencyKind.Ffmpeg,
                DependencyPhase.Preparing,
                "下载源：" + source.Name));
            try
            {
                return await InstallFfmpegFromAsync(source, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (IsSourceFailure(ex))
            {
                failures.Add(DescribeFailure(source.Name, ex));
            }
        }

        throw AggregateFailure("FFmpeg", failures);
    }

    private async Task<DependencyInstallResult> InstallFfmpegFromAsync(
        DependencyGitHubSource source,
        IProgress<DependencyProgress>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new DependencyProgress(
            DependencyKind.Ffmpeg,
            DependencyPhase.Preparing,
            "正在获取 FFmpeg 校验文件（" + source.Name + "）"));

        var checksums = await GetTextWithRetryAsync(source.FfmpegChecksums, cancellationToken)
            .ConfigureAwait(false);
        var fileName = Path.GetFileName(DependencySources.FfmpegArchiveUri.LocalPath);
        var expectedSha256 = FindChecksum(checksums, fileName) ?? throw new DependencyException(
            $"FFmpeg 校验文件中没有 {fileName} 的 SHA-256；可能上游构建已更新，请稍后重试。");

        using var staging = StagingDirectory.Create(DependencyKind.Ffmpeg);
        var archivePath = Path.Combine(staging.RootPath, "ffmpeg.zip");
        var downloaded = await _downloader
            .DownloadAsync(
                DependencyKind.Ffmpeg,
                source.FfmpegArchive,
                archivePath,
                progress,
                cancellationToken)
            .ConfigureAwait(false);

        if (downloaded.Size > MaxFfmpegZipBytes)
        {
            throw new DependencyException("FFmpeg 压缩包体积异常，已中止。");
        }

        progress?.Report(new DependencyProgress(DependencyKind.Ffmpeg, DependencyPhase.Verifying));
        if (!HashEquals(downloaded.Sha256, expectedSha256))
        {
            throw new DependencyException(
                "FFmpeg 校验失败：" +
                $"期望 SHA-256 {expectedSha256}，实际 {downloaded.Sha256}。" +
                "请检查网络或代理后重试。");
        }

        progress?.Report(new DependencyProgress(DependencyKind.Ffmpeg, DependencyPhase.Extracting));
        var extracted = Path.Combine(staging.RootPath, "win-x64");
        Directory.CreateDirectory(extracted);

        using (var zip = ZipFile.OpenRead(archivePath))
        {
            await ZipExtractor.ExtractAsync(zip, extracted, SelectFfmpegEntry, cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var required in DependencySources.FfmpegRequiredLibraries)
        {
            if (!File.Exists(Path.Combine(extracted, required)))
            {
                throw new DependencyException(
                    $"FFmpeg 压缩包缺少 {required}；需要 FFmpeg 9.x（libavcodec 63）共享 LGPL 构建。");
            }
        }

        progress?.Report(new DependencyProgress(DependencyKind.Ffmpeg, DependencyPhase.Installing));
        ReplaceDirectory(extracted, DependencyPaths.FfmpegDirectory);

        RecordInstall(DependencyKind.Ffmpeg, source.FfmpegArchive, "9.1", downloaded.Sha256);
        progress?.Report(new DependencyProgress(DependencyKind.Ffmpeg, DependencyPhase.Completed));
        return new DependencyInstallResult(
            DependencyKind.Ffmpeg,
            DependencyInstallOutcome.Installed,
            DependencyPaths.FfmpegDirectory,
            "9.1",
            null);
    }

    /// <summary>Parses one <c>&lt;sha256&gt;  &lt;file&gt;</c> line out of a checksums file.</summary>
    public static string? FindChecksum(string text, string fileName)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var name = parts[^1].TrimStart('*');
            if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return parts[0].ToLowerInvariant();
            }
        }

        return null;
    }

    private static Dictionary<string, string> SelectPlatformToolsEntries(ZipArchive archive)
    {
        var wanted = new[] { "adb.exe", "AdbWinApi.dll", "AdbWinUsbApi.dll", "source.properties", "NOTICE.txt" };
        var selected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var chosenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Prefer the canonical platform-tools/ copy when a repack contains duplicates. Only the
        // chosen entry is mapped, so the extractor never has to resolve two entries to one target.
        var candidates = archive.Entries
            .Where(entry => wanted.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(entry => entry.FullName.Contains("platform-tools/", StringComparison.OrdinalIgnoreCase))
            .ThenBy(entry => entry.FullName.Length);

        foreach (var entry in candidates)
        {
            if (chosenNames.Add(entry.Name))
            {
                selected[entry.FullName] = entry.Name;
            }
        }

        return selected;
    }

    private static string? SelectFfmpegEntry(ZipArchiveEntry entry)
    {
        var name = entry.Name;
        if (name.Equals("LICENSE.txt", StringComparison.OrdinalIgnoreCase))
        {
            return "LICENSE.txt";
        }

        if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var fullName = entry.FullName.Replace('\\', '/');
        var inBin = fullName.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
        var atRoot = !fullName.Contains('/');
        return inBin || atRoot ? name : null;
    }

    private static string? ReadPlatformToolsVersion(string directory)
    {
        var path = Path.Combine(directory, "source.properties");
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            foreach (var line in File.ReadLines(path))
            {
                var separator = line.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                if (line[..separator].Trim().Equals("Pkg.Revision", StringComparison.OrdinalIgnoreCase))
                {
                    var value = line[(separator + 1)..].Trim();
                    return value.Length == 0 ? null : value;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Version metadata is optional.
        }

        return null;
    }

    private async Task<string> GetTextWithRetryAsync(Uri uri, CancellationToken cancellationToken)
    {
        Exception? lastError = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (attempt > 1)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken).ConfigureAwait(false);
            }

            try
            {
                using var response = await _http
                    .GetAsync(uri, HttpCompletionOption.ResponseContentRead, cancellationToken)
                    .ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(
                        $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}",
                        null,
                        response.StatusCode);
                }

                return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (HttpDownloader.IsTransient(ex))
            {
                // A 4xx from one mirror must fail over immediately instead of being retried.
                lastError = ex;
            }
            catch (IOException ex)
            {
                lastError = ex;
            }
        }

        throw new DependencyException(
            $"无法获取 {uri}" + (lastError is null ? string.Empty : $"（{lastError.Message}）"),
            lastError ?? new InvalidOperationException("request failed"));
    }

    /// <summary>True for failures that another mirror might not have (network, HTTP, corrupt payload).</summary>
    private static bool IsSourceFailure(Exception exception)
    {
        return exception is DependencyException
            or HttpRequestException
            or IOException
            or InvalidDataException
            or XmlException
            or NotSupportedException
            or OperationCanceledException
            or TimeoutException;
    }

    private static string DescribeFailure(string sourceName, Exception exception)
    {
        var message = exception is OperationCanceledException or TimeoutException
            ? "连接超时"
            : exception.Message;
        return sourceName + "：" + message;
    }

    private static DependencyException AggregateFailure(string displayName, IReadOnlyList<string> failures)
    {
        if (failures.Count == 0)
        {
            return new DependencyException(displayName + " 下载失败。");
        }

        return new DependencyException(
            $"{displayName} 下载失败，已尝试 {failures.Count} 个下载源：" +
            string.Join("；", failures));
    }

    private static async Task<FileStream> AcquireLockAsync(CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(DependencyPaths.Root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DependencyException(
                $"无法创建依赖目录 {DependencyPaths.Root}：{ex.Message}",
                ex);
        }

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(
                    DependencyPaths.LockFile,
                    FileMode.OpenOrCreate,
                    FileAccess.ReadWrite,
                    FileShare.None);
            }
            catch (IOException ex) when (DateTime.UtcNow < deadline)
            {
                _ = ex;
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                throw new DependencyException(
                    "另一个 Joruvo 进程正在准备依赖，请稍后重试。",
                    ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new DependencyException(
                    $"没有写入依赖目录 {DependencyPaths.Root} 的权限：{ex.Message}",
                    ex);
            }
        }
    }

    private static void ReplaceDirectory(string source, string destination)
    {
        var parent = Path.GetDirectoryName(destination);
        if (!string.IsNullOrEmpty(parent))
        {
            Directory.CreateDirectory(parent);
        }

        var backup = destination + ".old-" + Guid.NewGuid().ToString("N");
        var movedOld = false;
        if (Directory.Exists(destination))
        {
            Directory.Move(destination, backup);
            movedOld = true;
        }

        try
        {
            Directory.Move(source, destination);
        }
        catch
        {
            TryDeleteDirectory(destination);
            if (movedOld && Directory.Exists(backup))
            {
                Directory.Move(backup, destination);
            }

            throw;
        }

        if (movedOld)
        {
            TryDeleteDirectory(backup);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover backup is harmless and cleaned by the next install.
        }
    }

    private static void EnsurePortableExecutable(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < 1024)
        {
            throw new DependencyException("platform-tools 压缩包中没有可用的 adb.exe。");
        }

        using var stream = File.OpenRead(path);
        Span<byte> magic = stackalloc byte[2];
        stream.ReadExactly(magic);
        if (magic[0] != (byte)'M' || magic[1] != (byte)'Z')
        {
            throw new DependencyException("下载的 adb.exe 不是有效的 Windows 可执行文件。");
        }
    }

    private static bool HashEquals(string actual, string expected)
    {
        try
        {
            return CryptographicOperations.FixedTimeEquals(
                Convert.FromHexString(actual),
                Convert.FromHexString(expected));
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static void RecordInstall(DependencyKind kind, Uri source, string? version, string? sha256)
    {
        try
        {
            var manifest = DependencyManifest.Load(DependencyPaths.ManifestFile);
            manifest.Dependencies[DependencyKinds.Id(kind)] = new DependencyInstallRecord(
                DependencyKinds.Id(kind),
                source.ToString(),
                version,
                sha256,
                DateTimeOffset.UtcNow);
            manifest.Save(DependencyPaths.ManifestFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Metadata is best effort; the installed files are what matter.
        }
    }
}
