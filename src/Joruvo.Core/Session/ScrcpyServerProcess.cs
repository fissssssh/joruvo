using System.Diagnostics;
using Joruvo.Core.Adb;

namespace Joruvo.Core.Session;

/// <summary>Owns the long-running `adb shell ... app_process ...` server process.</summary>
public sealed class ScrcpyServerProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _stdoutTask;
    private readonly Task _stderrTask;
    private int _disposed;

    private ScrcpyServerProcess(Process process)
    {
        _process = process;
        _process.Exited += OnExited;
        _stdoutTask = PumpAsync(process.StandardOutput);
        _stderrTask = PumpAsync(process.StandardError);
    }

    public event Action<string>? LogLine;

    public event Action<int>? Exited;

    public int ProcessId => _process.Id;

    public bool HasExited
    {
        get
        {
            try
            {
                return _process.HasExited;
            }
            catch
            {
                return true;
            }
        }
    }

    public static ScrcpyServerProcess Start(
        AdbClient adb,
        string serial,
        ScrcpyServerOptions options,
        bool tunnelForward)
    {
        var process = adb.StartShellProcess(serial, options.BuildServerArguments(tunnelForward));
        return new ScrcpyServerProcess(process);
    }

    private async Task PumpAsync(StreamReader reader)
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(_cts.Token).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                LogLine?.Invoke(line);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (ObjectDisposedException)
        {
            // Normal shutdown.
        }
        catch (IOException)
        {
            // adb died.
        }
    }

    private void OnExited(object? sender, EventArgs e)
    {
        int exitCode;
        try
        {
            exitCode = _process.ExitCode;
        }
        catch
        {
            exitCode = -1;
        }

        Exited?.Invoke(exitCode);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best effort.
        }

        try
        {
            await Task.WhenAll(_stdoutTask, _stderrTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch
        {
            // Best effort.
        }

        _process.Dispose();
        _cts.Dispose();
    }
}
