using System.Net.Http;

namespace Joruvo.Core.Dependencies;

/// <summary>
/// High-level entry point used by the WPF app and the CLI: detect, download and install the
/// non-NuGet runtime assets (adb, scrcpy-server and FFmpeg) into a per-user folder.
///
/// Nothing is written outside <see cref="DependencyPaths.Root"/>; in particular PATH, the registry
/// and Program Files are never touched, so uninstalling is just deleting the folder.
/// </summary>
public sealed class DependencyManager : IDisposable
{
    private readonly HttpClient _client;
    private readonly DependencyInstaller _installer;
    private bool _disposed;

    public DependencyManager()
        : this(null)
    {
    }

    /// <summary>Creates a manager; a custom handler makes the download paths unit-testable.</summary>
    public DependencyManager(HttpMessageHandler? handler)
    {
        _client = handler is null
            ? DependencyHttp.CreateClient()
            : new HttpClient(handler, disposeHandler: false)
            {
                Timeout = TimeSpan.FromMinutes(30),
            };

        _installer = new DependencyInstaller(_client);
    }

    public DependencyStatus Check(DependencyKind kind) => DependencyProbe.Check(kind);

    public IReadOnlyList<DependencyStatus> CheckAll() => DependencyProbe.CheckAll();

    public bool IsPresent(DependencyKind kind) => DependencyProbe.IsPresent(kind);

    /// <summary>Installs one missing dependency (or reinstalls it when <paramref name="force"/>).</summary>
    public Task<DependencyInstallResult> EnsureAsync(
        DependencyKind kind,
        bool force = false,
        IProgress<DependencyProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();
        return _installer.InstallAsync(kind, force, progress, cancellationToken);
    }

    /// <summary>Installs every missing dependency in order; failures do not stop the remaining ones.</summary>
    public async Task<IReadOnlyList<DependencyInstallResult>> EnsureAllAsync(
        bool force = false,
        IProgress<DependencyProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ThrowIfDisposed();

        var results = new List<DependencyInstallResult>(DependencyKinds.All.Count);
        foreach (var kind in DependencyKinds.All)
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(await _installer
                .InstallAsync(kind, force, progress, cancellationToken)
                .ConfigureAwait(false));
        }

        return results;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _client.Dispose();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
