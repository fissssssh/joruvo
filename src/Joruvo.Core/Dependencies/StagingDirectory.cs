namespace Joruvo.Core.Dependencies;

/// <summary>Disposable scratch folder under <c>deps/.staging</c>; removed even after a failure.</summary>
internal sealed class StagingDirectory : IDisposable
{
    private StagingDirectory(string rootPath)
    {
        RootPath = rootPath;
    }

    public string RootPath { get; }

    public static StagingDirectory Create(DependencyKind kind)
    {
        var root = DependencyPaths.StagingRoot;
        Directory.CreateDirectory(root);
        CleanStale(root);

        var path = Path.Combine(root, $"{DependencyKinds.Id(kind)}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return new StagingDirectory(path);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover staging folders are cleaned on the next install.
        }
    }

    private static void CleanStale(string root)
    {
        try
        {
            var cutoff = DateTime.UtcNow - TimeSpan.FromDays(1);
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                try
                {
                    if (Directory.GetLastWriteTimeUtc(directory) < cutoff)
                    {
                        Directory.Delete(directory, recursive: true);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Best effort.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort.
        }
    }
}
