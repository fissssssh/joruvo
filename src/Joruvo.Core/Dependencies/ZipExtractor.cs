using System.IO.Compression;

namespace Joruvo.Core.Dependencies;

/// <summary>
/// Safe zip extraction: callers map entries to relative target paths, the extractor rejects
/// traversal outside the destination and caps the total uncompressed size.
/// </summary>
internal static class ZipExtractor
{
    private const long MaxTotalExtractedBytes = 2L * 1024 * 1024 * 1024;

    public static async Task ExtractAsync(
        ZipArchive archive,
        string destinationRoot,
        Func<ZipArchiveEntry, string?> selectTarget,
        CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(destinationRoot);
        if (!root.EndsWith(Path.DirectorySeparatorChar))
        {
            root += Path.DirectorySeparatorChar;
        }

        long total = 0;
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in archive.Entries)
        {
            if (entry.Name.Length == 0 || entry.FullName.EndsWith('/'))
            {
                continue;
            }

            var target = selectTarget(entry);
            if (string.IsNullOrWhiteSpace(target))
            {
                continue;
            }

            total += entry.Length;
            if (total > MaxTotalExtractedBytes)
            {
                throw new DependencyException("压缩包解压后体积异常，已中止。");
            }

            var fullPath = Path.GetFullPath(Path.Combine(root, target));
            if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                throw new DependencyException($"压缩包包含非法路径：{entry.FullName}");
            }

            if (!written.Add(fullPath))
            {
                // Two archive entries mapped to the same file; keep the first one.
                continue;
            }

            var directory = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using var source = entry.Open();
            await using var destination = new FileStream(
                fullPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
        }
    }
}
