namespace Joruvo.Core.Adb;

/// <summary>
/// Polls <c>adb devices -l</c> in the background and publishes changes. A failed scan does not stop
/// the loop, so plugging adb/phone in later recovers without restarting the app.
/// </summary>
public sealed class AdbDeviceMonitor : IAsyncDisposable
{
    private readonly AdbClient _adb;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _stateLock = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private IReadOnlyList<AdbDevice> _devices = Array.Empty<AdbDevice>();
    private Exception? _lastError;
    private long _lastScanTicks;
    private int _started;
    private int _disposed;

    public AdbDeviceMonitor(AdbClient adb, TimeSpan? interval = null)
    {
        _adb = adb ?? throw new ArgumentNullException(nameof(adb));
        Interval = interval ?? TimeSpan.FromSeconds(2);
        if (Interval < TimeSpan.FromMilliseconds(250))
        {
            throw new ArgumentOutOfRangeException(nameof(interval), Interval, "Polling interval is too small.");
        }
    }

    public TimeSpan Interval { get; }

    public AdbClient Adb => _adb;

    /// <summary>Latest successfully scanned device list (never null).</summary>
    public IReadOnlyList<AdbDevice> Devices => Volatile.Read(ref _devices);

    public Exception? LastError => Volatile.Read(ref _lastError);

    public DateTimeOffset? LastScanAt
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastScanTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    /// <summary>Raised on a worker thread when the device list changes.</summary>
    public event Action<IReadOnlyList<AdbDevice>>? DevicesChanged;

    /// <summary>Raised on a worker thread when the scan error changes (null = recovered).</summary>
    public event Action<Exception?>? ErrorChanged;

    /// <summary>Raised on a worker thread after every scan attempt (success or failure).</summary>
    public event Action? Scanned;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token), CancellationToken.None);
    }

    /// <summary>Force a scan now. Errors are reported through <see cref="ErrorChanged"/>.</summary>
    public async Task<IReadOnlyList<AdbDevice>> RefreshAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        await ScanAsync(cancellationToken).ConfigureAwait(false);
        return Devices;
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await ScanAsync(cancellationToken).ConfigureAwait(false);
                if (!await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }

    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var devices = await _adb.GetDevicesAsync(cancellationToken).ConfigureAwait(false);

            var changed = !SequenceEqual(Devices, devices);
            Volatile.Write(ref _devices, devices);
            SetError(null);
            if (changed)
            {
                DevicesChanged?.Invoke(devices);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SetError(ex);
        }
        finally
        {
            Interlocked.Exchange(ref _lastScanTicks, DateTimeOffset.UtcNow.UtcTicks);
            _gate.Release();
            Scanned?.Invoke();
        }
    }

    private void SetError(Exception? exception)
    {
        Exception? previous;
        lock (_stateLock)
        {
            previous = _lastError;
            _lastError = exception;
        }

        if (ReferenceEquals(previous, exception))
        {
            return;
        }

        if (previous is not null &&
            exception is not null &&
            string.Equals(previous.Message, exception.Message, StringComparison.Ordinal))
        {
            return;
        }

        ErrorChanged?.Invoke(exception);
    }

    private static bool SequenceEqual(IReadOnlyList<AdbDevice> left, IReadOnlyList<AdbDevice> right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left.Count != right.Count)
        {
            return false;
        }

        for (var i = 0; i < left.Count; i++)
        {
            if (left[i] != right[i])
            {
                return false;
            }
        }

        return true;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (_cts is not null)
        {
            await _cts.CancelAsync().ConfigureAwait(false);
        }

        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Normal shutdown.
            }
        }

        _cts?.Dispose();
        _gate.Dispose();
    }
}
