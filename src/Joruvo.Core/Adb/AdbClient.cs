using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Joruvo.Core.Adb;

/// <summary>Thin, async wrapper around the adb command line (the same strategy as scrcpy).</summary>
public sealed class AdbClient
{
    public AdbClient(string? adbPath = null, int? serverPort = null)
    {
        AdbPath = AdbLocator.Find(adbPath);
        ServerPort = serverPort;
    }

    public string AdbPath { get; }

    public int? ServerPort { get; }

    public async Task<AdbResult> RunAsync(
        IReadOnlyList<string> arguments,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        if (Path.IsPathFullyQualified(AdbPath) && !File.Exists(AdbPath))
        {
            throw new AdbException(
                $"找不到 adb：{AdbPath}。请安装 Android SDK Platform-Tools，或在设置中选择 adb.exe。",
                new AdbResult(-1, string.Empty, string.Empty));
        }

        var psi = CreateStartInfo();
        foreach (var argument in WithGlobalOptions(arguments))
        {
            psi.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start())
            {
                throw new AdbException(
                    $"无法启动 adb：{AdbPath}",
                    new AdbResult(-1, string.Empty, string.Empty));
            }
        }
        catch (Win32Exception ex)
        {
            throw new AdbException(
                $"找不到 adb：{AdbPath}。请安装 Android SDK Platform-Tools，或在设置中选择 adb.exe。",
                new AdbResult(-1, string.Empty, ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            throw new AdbException(
                $"无法启动 adb：{AdbPath}",
                new AdbResult(-1, string.Empty, ex.Message));
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout ?? TimeSpan.FromSeconds(30));

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        var stdout = await stdoutTask.ConfigureAwait(false);
        var stderr = await stderrTask.ConfigureAwait(false);
        return new AdbResult(process.ExitCode, stdout, stderr);
    }

    public async Task StartServerAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            ["start-server"],
            TimeSpan.FromSeconds(30),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException("Failed to start the adb server.", result);
        }
    }

    public async Task<IReadOnlyList<AdbDevice>> GetDevicesAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            ["devices", "-l"],
            TimeSpan.FromSeconds(15),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException("`adb devices -l` failed.", result);
        }

        return AdbOutputParser.ParseDevices(result.StdOut);
    }

    /// <summary>Read <c>adb version</c> (first line, e.g. "Android Debug Bridge version 1.0.41").</summary>
    public async Task<string> GetVersionAsync(CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            ["version"],
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException("`adb version` failed.", result);
        }

        return result.StdOut
            .Split('\n')
            .Select(line => line.Trim())
            .FirstOrDefault(line => line.Length > 0) ?? "adb";
    }

    /// <summary>Connect to a phone over TCP/IP (<c>adb connect HOST[:PORT]</c>).</summary>
    public async Task<AdbConnectResult> ConnectAsync(
        string address,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        var result = await RunAsync(
            ["connect", address],
            TimeSpan.FromSeconds(20),
            cancellationToken).ConfigureAwait(false);
        return AdbOutputParser.ParseConnect(result.CombinedOutput, result.ExitCode);
    }

    /// <summary>Disconnect a TCP/IP transport, or all of them when <paramref name="address"/> is null.</summary>
    public Task<AdbResult> DisconnectAsync(
        string? address = null,
        CancellationToken cancellationToken = default)
    {
        string[] arguments = string.IsNullOrWhiteSpace(address)
            ? ["disconnect"]
            : ["disconnect", address];
        return RunAsync(
            arguments,
            TimeSpan.FromSeconds(10),
            cancellationToken);
    }

    /// <summary>
    /// Disconnect a wireless device by serial. For mDNS auto-connected serials (e.g.
    /// <c>adb-xxx._adb-tls-connect._tcp</c>), also resolves and disconnects the advertised
    /// host:port endpoint when disconnecting by serial alone does not match.
    /// </summary>
    public async Task<AdbResult> DisconnectDeviceAsync(
        string serial,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);

        string? mdnsEndpoint = null;
        if (AdbDeviceKinds.IsMdnsSerial(serial))
        {
            try
            {
                var services = await GetMdnsServicesAsync(cancellationToken).ConfigureAwait(false);
                mdnsEndpoint = AdbDeviceKinds.FindMdnsEndpoint(serial, services);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Best effort; fall back to disconnecting by serial directly.
            }
        }

        var result = await DisconnectAsync(serial, cancellationToken).ConfigureAwait(false);
        if (mdnsEndpoint is not null &&
            (!result.Success ||
             result.CombinedOutput.Contains("no such device", StringComparison.OrdinalIgnoreCase) ||
             result.CombinedOutput.Contains("error:", StringComparison.OrdinalIgnoreCase)))
        {
            var endpointResult = await DisconnectAsync(mdnsEndpoint, cancellationToken).ConfigureAwait(false);
            if (endpointResult.Success)
            {
                return endpointResult;
            }
        }

        return result;
    }

    /// <summary>Pair with a phone using Android 11+ wireless debugging (<c>adb pair</c>).</summary>
    public async Task<AdbPairResult> PairAsync(
        string address,
        string code,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(address);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var result = await RunAsync(
            ["pair", address, code.Trim()],
            TimeSpan.FromSeconds(30),
            cancellationToken).ConfigureAwait(false);
        return AdbOutputParser.ParsePair(result.CombinedOutput, result.ExitCode);
    }

    /// <summary>Restart adbd in TCP mode on the USB device (<c>adb tcpip PORT</c>).</summary>
    public async Task<string> TcpIpAsync(
        string serial,
        int port = 5555,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be in [1, 65535].");
        }

        var result = await RunAsync(
            ["-s", serial, "tcpip", port.ToString(CultureInfo.InvariantCulture)],
            TimeSpan.FromSeconds(20),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException($"无法开启无线调试（tcpip {port}）。", result);
        }

        return result.CombinedOutput.Trim();
    }

    /// <summary>Return adbd to USB mode (<c>adb usb</c>).</summary>
    public async Task<string> UsbAsync(string serial, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        var result = await RunAsync(
            ["-s", serial, "usb"],
            TimeSpan.FromSeconds(20),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException("无法切回 USB 模式。", result);
        }

        return result.CombinedOutput.Trim();
    }

    /// <summary>Read the Wi-Fi IPv4 address of a device (null when Wi-Fi is off).</summary>
    public async Task<string?> GetWirelessAddressAsync(
        string serial,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        var output = await ShellAsync(
            serial,
            "ip -f inet addr 2>/dev/null || ip route 2>/dev/null || true",
            cancellationToken).ConfigureAwait(false);
        return AdbOutputParser.ParseWirelessAddress(output);
    }

    /// <summary>List Android 11+ wireless-debugging services advertised over mDNS.</summary>
    public async Task<IReadOnlyList<MdnsService>> GetMdnsServicesAsync(
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            ["mdns", "services"],
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException("`adb mdns services` 不可用（需要 platform-tools 31+）。", result);
        }

        return AdbOutputParser.ParseMdnsServices(result.StdOut);
    }

    /// <summary>Read model, Android version, resolution and density in one shell round-trip.</summary>
    public async Task<AdbDeviceDetails> GetDeviceDetailsAsync(
        string serial,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        var result = await RunAsync(
            ["-s", serial, "shell", "getprop; wm size; wm density"],
            TimeSpan.FromSeconds(20),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success && string.IsNullOrWhiteSpace(result.StdOut))
        {
            throw new AdbException("读取设备信息失败。", result);
        }

        return AdbOutputParser.ParseDeviceDetails(result.StdOut);
    }

    /// <summary>Ask adb to reconnect offline/unauthorized devices (<c>adb reconnect</c>).</summary>
    public Task<AdbResult> ReconnectAsync(
        string? mode = null,
        CancellationToken cancellationToken = default)
    {
        string[] arguments = string.IsNullOrWhiteSpace(mode)
            ? ["reconnect"]
            : ["reconnect", mode];
        return RunAsync(
            arguments,
            TimeSpan.FromSeconds(10),
            cancellationToken);
    }

    public async Task<string> GetPropAsync(
        string serial,
        string property,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            ["-s", serial, "shell", "getprop", property],
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException($"Failed to read property '{property}'.", result);
        }

        return result.StdOut.Trim();
    }

    public async Task PushAsync(
        string serial,
        string localPath,
        string remotePath,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            ["-s", serial, "push", localPath, remotePath],
            TimeSpan.FromMinutes(2),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException($"Failed to push '{localPath}' to '{remotePath}'.", result);
        }
    }

    public async Task ForwardAsync(
        string serial,
        int localPort,
        string remoteSocket,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            ["-s", serial, "forward", $"tcp:{localPort}", $"localabstract:{remoteSocket}"],
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException($"Failed to create adb forward on port {localPort}.", result);
        }
    }

    public async Task ReverseAsync(
        string serial,
        int localPort,
        string remoteSocket,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            ["-s", serial, "reverse", $"localabstract:{remoteSocket}", $"tcp:{localPort}"],
            TimeSpan.FromSeconds(10),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException($"Failed to create adb reverse on port {localPort}.", result);
        }
    }

    public Task<AdbResult> RemoveForwardAsync(
        string serial,
        int localPort,
        CancellationToken cancellationToken = default)
    {
        return RunAsync(
            ["-s", serial, "forward", "--remove", $"tcp:{localPort}"],
            TimeSpan.FromSeconds(5),
            cancellationToken);
    }

    public Task<AdbResult> RemoveReverseAsync(
        string serial,
        string remoteSocket,
        CancellationToken cancellationToken = default)
    {
        return RunAsync(
            ["-s", serial, "reverse", "--remove", $"localabstract:{remoteSocket}"],
            TimeSpan.FromSeconds(5),
            cancellationToken);
    }

    public async Task<string> ShellAsync(
        string serial,
        string command,
        CancellationToken cancellationToken = default)
    {
        var result = await RunAsync(
            ["-s", serial, "shell", command],
            TimeSpan.FromSeconds(30),
            cancellationToken).ConfigureAwait(false);
        if (!result.Success)
        {
            throw new AdbException($"Shell command failed: {command}", result);
        }

        return result.StdOut;
    }

    /// <summary>
    /// Starts a long-running `adb shell` process (used for the scrcpy server). The caller owns
    /// the process and must drain its stdout/stderr.
    /// </summary>
    public Process StartShellProcess(string serial, IReadOnlyList<string> commandArguments)
    {
        var psi = CreateStartInfo();
        foreach (var argument in WithGlobalOptions(["-s", serial, "shell", .. commandArguments]))
        {
            psi.ArgumentList.Add(argument);
        }

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        if (!process.Start())
        {
            throw new AdbException("Failed to start the scrcpy server process.", new AdbResult(-1, string.Empty, string.Empty));
        }

        return process;
    }

    private ProcessStartInfo CreateStartInfo()
    {
        return new ProcessStartInfo(AdbPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
    }

    private IEnumerable<string> WithGlobalOptions(IEnumerable<string> arguments)
    {
        if (ServerPort is { } port)
        {
            yield return "-P";
            yield return port.ToString(CultureInfo.InvariantCulture);
        }

        foreach (var argument in arguments)
        {
            yield return argument;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best effort.
        }
    }
}
