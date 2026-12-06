namespace Joruvo.Keymap;

/// <summary>
/// Polls the foreground Android package (normally via <c>dumpsys window</c>) and raises
/// <see cref="PackageChanged"/> when it changes. The probe is injected so the monitor stays
/// UI-independent and testable; all exceptions are non-fatal.
/// </summary>
public sealed class ForegroundAppMonitor : IDisposable
{
    private readonly Func<CancellationToken, Task<string?>> _probe;
    private readonly TimeSpan _interval;
    private readonly Action<string>? _log;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private string? _currentPackage;
    private string? _lastError;

    public ForegroundAppMonitor(
        Func<CancellationToken, Task<string?>> probe,
        TimeSpan? interval = null,
        Action<string>? log = null)
    {
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _interval = interval ?? TimeSpan.FromSeconds(2);
        _log = log;
    }

    public string? CurrentPackage
    {
        get
        {
            lock (this)
            {
                return _currentPackage;
            }
        }
    }

    public event Action<string?>? PackageChanged;

    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public void Stop()
    {
        var cts = _cts;
        _cts = null;
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }

        _loop = null;
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            string? package;
            try
            {
                package = await _probe(cancellationToken).ConfigureAwait(false);
                _lastError = null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // A transient adb failure must not clear the current profile.
                if (!string.Equals(_lastError, ex.Message, StringComparison.Ordinal))
                {
                    _lastError = ex.Message;
                    _log?.Invoke("keymap: foreground probe failed — " + ex.Message);
                }

                package = null;
                await DelayAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            var changed = false;
            lock (this)
            {
                if (!string.Equals(_currentPackage, package, StringComparison.Ordinal))
                {
                    _currentPackage = package;
                    changed = true;
                }
            }

            if (changed)
            {
                try
                {
                    PackageChanged?.Invoke(package);
                }
                catch (Exception ex)
                {
                    _log?.Invoke("keymap: foreground handler failed — " + ex.Message);
                }
            }

            await DelayAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DelayAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(_interval, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Stop requested.
        }
    }

    public void Dispose()
    {
        Stop();
    }
}
