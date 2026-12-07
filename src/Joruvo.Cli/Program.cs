using System.Globalization;
using Joruvo.Core.Adb;
using Joruvo.Core.Dependencies;
using Joruvo.Core.Protocol;
using Joruvo.Core.Session;
using Joruvo.Keymap;

namespace Joruvo.Cli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        try
        {
            return await RunAsync(args).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("cancelled.");
            return 130;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"error: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintHelp();
            return 0;
        }

        var command = args[0];
        var adbPath = GetOption(args, "--adb");
        var serial = GetOption(args, "--serial");
        var server = GetOption(args, "--server");
        var forward = HasFlag(args, "--forward");
        var port = int.TryParse(GetOption(args, "--port"), out var parsedPort)
            ? parsedPort
            : ScrcpyProtocol.DefaultPort;

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        return command switch
        {
            "devices" => await ListDevicesAsync(adbPath, HasFlag(args, "--mdns"), cts.Token).ConfigureAwait(false),
            "connect" => await ConnectAsync(args, adbPath, cts.Token).ConfigureAwait(false),
            "pair" => await PairAsync(args, adbPath, cts.Token).ConfigureAwait(false),
            "disconnect" => await DisconnectAsync(args, adbPath, cts.Token).ConfigureAwait(false),
            "tcpip" => await TcpIpAsync(args, adbPath, cts.Token).ConfigureAwait(false),
            "probe" => await ProbeAsync(args, adbPath, serial, server, port, forward, cts.Token).ConfigureAwait(false),
            "tap" => await TapAsync(args, adbPath, serial, server, port, forward, cts.Token).ConfigureAwait(false),
            "swipe" => await SwipeAsync(args, adbPath, serial, server, port, forward, cts.Token).ConfigureAwait(false),
            "key" => await KeyAsync(args, adbPath, serial, server, port, forward, cts.Token).ConfigureAwait(false),
            "keymap" => KeymapCommand(args),
            "deps" => await DependenciesAsync(args, cts.Token).ConfigureAwait(false),
            _ => Unknown(command),
        };
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"unknown command: {command}");
        PrintHelp();
        return 2;
    }

    private static async Task<int> ListDevicesAsync(string? adbPath, bool mdns, CancellationToken cancellationToken)
    {
        var adb = new AdbClient(adbPath);
        await adb.StartServerAsync(cancellationToken).ConfigureAwait(false);
        var devices = await adb.GetDevicesAsync(cancellationToken).ConfigureAwait(false);
        if (devices.Count == 0)
        {
            Console.WriteLine("No devices. Enable USB debugging and authorize this computer.");
        }
        else
        {
            Console.WriteLine($"{"serial",-24} {"transport",-10} {"state",-14} model");
            foreach (var device in devices)
            {
                Console.WriteLine(
                    $"{device.Serial,-24} {AdbDeviceKinds.Describe(device.Kind),-10} {device.State,-14} {device.Model ?? "-"}");
            }
        }

        if (mdns)
        {
            Console.WriteLine();
            var services = await adb.GetMdnsServicesAsync(cancellationToken).ConfigureAwait(false);
            if (services.Count == 0)
            {
                Console.WriteLine("No wireless-debugging mDNS services discovered.");
            }
            else
            {
                foreach (var service in services)
                {
                    var kind = service.IsPairing ? "pairing" : service.IsConnect ? "connect" : "other";
                    Console.WriteLine($"mdns {kind,-8} {service.Endpoint,-24} {service.Name}");
                }
            }
        }

        return 0;
    }

    private static async Task<int> ConnectAsync(string[] args, string? adbPath, CancellationToken cancellationToken)
    {
        var text = GetOption(args, "--address") ?? GetOption(args, "--host") ?? Positional(args, 1);
        if (!WirelessEndpoint.TryParse(text, 5555, out var endpoint))
        {
            throw new ArgumentException("missing or invalid --address (for example --address 192.168.1.5:5555).");
        }

        var adb = new AdbClient(adbPath);
        var result = await adb.ConnectAsync(endpoint.Address, cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"{result.Status}: {result.Message}");
        return result.Success ? 0 : 1;
    }

    private static async Task<int> PairAsync(string[] args, string? adbPath, CancellationToken cancellationToken)
    {
        var text = GetOption(args, "--address") ?? Positional(args, 1);
        var code = GetOption(args, "--code") ?? Positional(args, 2);
        if (!WirelessEndpoint.TryParse(text, 0, out var endpoint))
        {
            throw new ArgumentException(
                "missing or invalid pairing --address (for example --address 192.168.1.5:37123).");
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            throw new ArgumentException("missing --code (the 6-digit pairing code shown on the phone).");
        }

        var adb = new AdbClient(adbPath);
        var result = await adb.PairAsync(endpoint.Address, code, cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"{(result.Success ? "paired" : "failed")}: {result.Message}");
        return result.Success ? 0 : 1;
    }

    private static async Task<int> DisconnectAsync(string[] args, string? adbPath, CancellationToken cancellationToken)
    {
        var text = GetOption(args, "--address") ?? Positional(args, 1);
        string? address = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            if (!WirelessEndpoint.TryParse(text, 5555, out var endpoint))
            {
                throw new ArgumentException("invalid --address (for example --address 192.168.1.5:5555).");
            }

            address = endpoint.Address;
        }

        var adb = new AdbClient(adbPath);
        var result = await adb.DisconnectAsync(address, cancellationToken).ConfigureAwait(false);
        Console.WriteLine(result.CombinedOutput.Trim());
        return result.Success ? 0 : 1;
    }

    private static async Task<int> TcpIpAsync(string[] args, string? adbPath, CancellationToken cancellationToken)
    {
        var adb = new AdbClient(adbPath);
        var selected = await SelectSerialAsync(adb, GetOption(args, "--serial"), cancellationToken).ConfigureAwait(false);
        var port = int.TryParse(GetOption(args, "--port"), out var parsed) ? parsed : 5555;
        var address = await adb.GetWirelessAddressAsync(selected, cancellationToken).ConfigureAwait(false);
        var output = await adb.TcpIpAsync(selected, port, cancellationToken).ConfigureAwait(false);
        Console.WriteLine(output);
        if (address is not null)
        {
            Console.WriteLine($"phone Wi-Fi address: {address}:{port}");
            Console.WriteLine($"connect with: adb connect {address}:{port}");
        }
        else
        {
            Console.WriteLine("phone Wi-Fi address not found; connect Wi-Fi and run `ip -f inet addr` on the device.");
        }

        return 0;
    }

    private static async Task<int> ProbeAsync(
        string[] args,
        string? adbPath,
        string? serial,
        string? server,
        int port,
        bool forward,
        CancellationToken cancellationToken)
    {
        var adb = new AdbClient(adbPath);
        var selected = await SelectSerialAsync(adb, serial, cancellationToken).ConfigureAwait(false);
        var options = CreateOptions(adbPath, server, port, forward, video: true, audio: !HasFlag(args, "--no-audio"));
        var duration = int.TryParse(GetOption(args, "--duration"), out var seconds) ? seconds : 10;

        await using var session = await ScrcpySession.ConnectAsync(
            selected,
            options,
            line => Console.WriteLine(line),
            cancellationToken).ConfigureAwait(false);

        session.StartPumps(cancellationToken);
        var video = await session.WaitForVideoSessionAsync(TimeSpan.FromSeconds(15), cancellationToken)
            .ConfigureAwait(false);

        Console.WriteLine($"device : {session.DeviceName}");
        Console.WriteLine($"video  : {video.Width}x{video.Height} {CodecIds.Name(session.Video!.Codec)}");
        if (session.VideoPump is not null)
        {
            Console.WriteLine("stream : reading video packets (no decode)");
        }

        var deadline = duration <= 0 ? DateTime.MaxValue : DateTime.UtcNow.AddSeconds(duration);
        long lastPackets = 0;
        while (DateTime.UtcNow < deadline && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
            var pump = session.VideoPump;
            if (pump is null)
            {
                break;
            }

            var packets = pump.Packets;
            var audio = session.AudioPump is null
                ? string.Empty
                : $" audio={session.AudioPump.Packets}";
            Console.WriteLine(
                $"fps~{packets - lastPackets,3}  packets={packets,8}  bytes={pump.Bytes,12:N0}  key={pump.KeyFrames,6}{audio}");
            lastPackets = packets;
        }

        return 0;
    }

    private static async Task<int> TapAsync(
        string[] args,
        string? adbPath,
        string? serial,
        string? server,
        int port,
        bool forward,
        CancellationToken cancellationToken)
    {
        var x = GetDouble(args, "--x", 0.5);
        var y = GetDouble(args, "--y", 0.5);
        var duration = int.TryParse(GetOption(args, "--duration"), out var ms) ? Math.Max(16, ms) : 60;

        var options = CreateOptions(adbPath, server, port, forward, video: true, audio: false);
        await using var session = await ConnectAndWaitForVideoAsync(serial, options, cancellationToken)
            .ConfigureAwait(false);

        var video = session.CurrentVideoSession!.Value;
        var px = ToPixel(x, video.Width);
        var py = ToPixel(y, video.Height);
        var control = session.Control ?? throw new InvalidOperationException("control socket is disabled");

        var down = false;
        try
        {
            control.TouchDown(0, px, py, video.Width, video.Height);
            down = true;
            await Task.Delay(duration, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (down)
            {
                control.TouchUp(0, px, py, video.Width, video.Height);
                await Task.Delay(120, CancellationToken.None).ConfigureAwait(false);
            }
        }

        Console.WriteLine($"tap: ({x:0.###}, {y:0.###}) -> ({px}, {py}) on {video.Width}x{video.Height}");
        return 0;
    }

    private static async Task<int> SwipeAsync(
        string[] args,
        string? adbPath,
        string? serial,
        string? server,
        int port,
        bool forward,
        CancellationToken cancellationToken)
    {
        var x1 = GetDouble(args, "--x1", 0.2);
        var y1 = GetDouble(args, "--y1", 0.8);
        var x2 = GetDouble(args, "--x2", 0.2);
        var y2 = GetDouble(args, "--y2", 0.6);
        var duration = int.TryParse(GetOption(args, "--duration"), out var ms) ? Math.Max(32, ms) : 300;

        var options = CreateOptions(adbPath, server, port, forward, video: true, audio: false);
        await using var session = await ConnectAndWaitForVideoAsync(serial, options, cancellationToken)
            .ConfigureAwait(false);

        var video = session.CurrentVideoSession!.Value;
        var control = session.Control ?? throw new InvalidOperationException("control socket is disabled");
        var startX = ToPixel(x1, video.Width);
        var startY = ToPixel(y1, video.Height);
        var endX = ToPixel(x2, video.Width);
        var endY = ToPixel(y2, video.Height);
        var steps = Math.Max(2, duration / 8);

        var down = false;
        try
        {
            control.TouchDown(0, startX, startY, video.Width, video.Height);
            down = true;
            for (var i = 1; i <= steps; i++)
            {
                var t = i / (double)steps;
                var px = (int)Math.Round(startX + (endX - startX) * t);
                var py = (int)Math.Round(startY + (endY - startY) * t);
                control.TouchMove(0, px, py, video.Width, video.Height);
                await Task.Delay(Math.Max(1, duration / steps), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            if (down)
            {
                control.TouchUp(0, endX, endY, video.Width, video.Height);
                await Task.Delay(120, CancellationToken.None).ConfigureAwait(false);
            }
        }

        Console.WriteLine(
            $"swipe: ({x1:0.###}, {y1:0.###}) -> ({x2:0.###}, {y2:0.###}) in {duration} ms on {video.Width}x{video.Height}");
        return 0;
    }

    private static async Task<int> KeyAsync(
        string[] args,
        string? adbPath,
        string? serial,
        string? server,
        int port,
        bool forward,
        CancellationToken cancellationToken)
    {
        var codeText = GetOption(args, "--code")
            ?? throw new ArgumentException("missing --code (for example --code BACK).");
        if (!AndroidKeyCode.TryParse(codeText, out var keyCode))
        {
            throw new ArgumentException($"unknown key code: {codeText}");
        }

        var adb = new AdbClient(adbPath);
        var selected = await SelectSerialAsync(adb, serial, cancellationToken).ConfigureAwait(false);
        var options = CreateOptions(adbPath, server, port, forward, video: false, audio: false);

        await using var session = await ScrcpySession.ConnectAsync(
            selected,
            options,
            line => Console.WriteLine(line),
            cancellationToken).ConfigureAwait(false);

        var control = session.Control ?? throw new InvalidOperationException("control socket is disabled");
        control.KeyTap(keyCode);
        await Task.Delay(150, cancellationToken).ConfigureAwait(false);
        Console.WriteLine($"key: {codeText} ({keyCode})");
        return 0;
    }

    private static int KeymapCommand(string[] args)
    {
        var target = Positional(args, 1) ?? ".";
        var files = new List<string>();
        if (Directory.Exists(target))
        {
            files.AddRange(Directory.EnumerateFiles(target, "*.json", SearchOption.TopDirectoryOnly)
                .Order(StringComparer.OrdinalIgnoreCase));
        }
        else if (File.Exists(target))
        {
            files.Add(target);
        }
        else
        {
            Console.Error.WriteLine($"keymap: no such file or directory: {target}");
            return 2;
        }

        if (files.Count == 0)
        {
            Console.Error.WriteLine($"keymap: no *.json profiles in {target}");
            return 2;
        }

        var failed = 0;
        foreach (var file in files)
        {
            var result = KeymapLoader.LoadFile(file);
            if (result.IsValid)
            {
                var profile = result.Compiled!;
                Console.WriteLine(
                    $"OK   {Path.GetFileName(file),-28} name=\"{profile.Name}\" " +
                    $"package={(profile.Package ?? "-")} priority={profile.Priority} " +
                    $"bindings={profile.BindingCount} " +
                    $"mouseLook={(profile.LookPointer >= 0 ? profile.LookPointer.ToString() : "-")} " +
                    $"switch={(profile.SwitchKey is { } switchKey ? KeymapNames.Describe(switchKey) : "-")}");
            }
            else
            {
                failed++;
                Console.WriteLine($"FAIL {Path.GetFileName(file)}");
            }

            foreach (var issue in result.Issues)
            {
                Console.WriteLine("  " + issue);
            }
        }

        Console.WriteLine($"{files.Count - failed}/{files.Count} profile(s) valid.");
        return failed == 0 ? 0 : 2;
    }

    private static async Task<int> DependenciesAsync(string[] args, CancellationToken cancellationToken)
    {
        var kinds = ParseDependencyKinds(GetOption(args, "--kind"));
        if (kinds.Count == 0)
        {
            return 2;
        }

        var sourceText = GetOption(args, "--source");
        DependencySourceMode sourceMode;
        if (sourceText is null)
        {
            sourceMode = DependencySourceModes.FromEnvironment();
        }
        else if (!DependencySourceModes.TryParse(sourceText, out sourceMode))
        {
            Console.Error.WriteLine($"deps: unknown --source '{sourceText}' (expected auto or official).");
            return 2;
        }

        using var manager = new DependencyManager(sourceMode: sourceMode);
        var statuses = kinds.Select(manager.Check).ToList();

        Console.WriteLine("Dependency folder: " + DependencyPaths.Root);
        Console.WriteLine("(downloaded there only; nothing is installed system-wide)");
        Console.WriteLine("下载源：" + DependencySourceModes.Describe(sourceMode));
        Console.WriteLine();

        foreach (var status in statuses)
        {
            var name = DependencyKinds.DisplayName(status.Kind).PadRight(14);
            Console.WriteLine(status.Present
                ? $"  {name} ready    {status.Path}"
                : $"  {name} missing");
        }

        if (HasFlag(args, "--check"))
        {
            Console.WriteLine();
            return statuses.All(status => status.Present) ? 0 : 1;
        }

        var force = HasFlag(args, "--force");
        var pending = force
            ? kinds
            : statuses.Where(status => !status.Present).Select(status => status.Kind).ToList();

        if (pending.Count == 0)
        {
            Console.WriteLine();
            Console.WriteLine("All dependencies are ready.");
            return 0;
        }

        Console.WriteLine();
        var progress = new ConsoleDependencyProgress();
        var results = new List<DependencyInstallResult>();
        foreach (var kind in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Console.WriteLine($"{DependencyKinds.DisplayName(kind)}:");
            results.Add(await manager
                .EnsureAsync(kind, force, progress, cancellationToken)
                .ConfigureAwait(false));
            Console.WriteLine();
        }

        var ready = true;
        foreach (var result in results)
        {
            var name = DependencyKinds.DisplayName(result.Kind).PadRight(14);
            if (result.Ready)
            {
                var version = result.Version is null ? string.Empty : $" ({result.Version})";
                Console.WriteLine($"  {name} ok       {result.Path}{version}");
            }
            else
            {
                ready = false;
                Console.WriteLine($"  {name} FAILED   {result.Error}");
            }
        }

        // Re-probe every selected kind so `--force` failures are reflected as well.
        ready &= kinds.All(manager.IsPresent);
        return ready ? 0 : 1;
    }

    private static IReadOnlyList<DependencyKind> ParseDependencyKinds(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return DependencyKinds.All;
        }

        var kinds = new List<DependencyKind>();
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!DependencyKinds.TryParse(part, out var kind))
            {
                Console.Error.WriteLine($"deps: unknown dependency '{part}' (expected adb, ffmpeg or scrcpy-server).");
                return [];
            }

            if (!kinds.Contains(kind))
            {
                kinds.Add(kind);
            }
        }

        if (kinds.Count == 0)
        {
            Console.Error.WriteLine("deps: --kind needs at least one of adb, ffmpeg, scrcpy-server.");
        }

        return kinds;
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return $"{value:0.#} {units[unit]}";
    }

    private sealed class ConsoleDependencyProgress : IProgress<DependencyProgress>
    {
        private readonly Dictionary<DependencyKind, int> _lastPercent = new();
        private bool _lineOpen;

        public void Report(DependencyProgress value)
        {
            var name = DependencyKinds.DisplayName(value.Kind);
            switch (value.Phase)
            {
                case DependencyPhase.Downloading when value.Fraction is { } fraction:
                    var percent = (int)Math.Round(fraction * 100);
                    if (_lastPercent.TryGetValue(value.Kind, out var last) && percent == last)
                    {
                        return;
                    }

                    _lastPercent[value.Kind] = percent;
                    Console.Write(
                        $"\r  {name}  {percent,3}%  " +
                        $"{FormatBytes(value.BytesReceived)} / {FormatBytes(value.TotalBytes ?? value.BytesReceived)}   ");
                    _lineOpen = true;
                    break;
                case DependencyPhase.Downloading:
                    break;
                case DependencyPhase.Completed:
                    EndLine();
                    Console.WriteLine($"  {name}  done");
                    break;
                case DependencyPhase.Failed:
                    EndLine();
                    Console.WriteLine($"  {name}  FAILED: {value.Detail}");
                    break;
                default:
                    EndLine();
                    Console.WriteLine(value.Detail is { Length: > 0 } detail
                        ? $"  {name}  {value.Phase.ToString().ToLowerInvariant()}: {detail}"
                        : $"  {name}  {value.Phase.ToString().ToLowerInvariant()}");
                    break;
            }
        }

        private void EndLine()
        {
            if (!_lineOpen)
            {
                return;
            }

            Console.WriteLine();
            _lineOpen = false;
        }
    }

    private static async Task<ScrcpySession> ConnectAndWaitForVideoAsync(
        string? serial,
        ScrcpyServerOptions options,
        CancellationToken cancellationToken)
    {
        var adb = new AdbClient(options.AdbPath, options.AdbServerPort);
        var selected = await SelectSerialAsync(adb, serial, cancellationToken).ConfigureAwait(false);
        var session = await ScrcpySession.ConnectAsync(
            selected,
            options,
            line => Console.WriteLine(line),
            cancellationToken).ConfigureAwait(false);

        try
        {
            session.StartPumps(cancellationToken);
            await session.WaitForVideoSessionAsync(TimeSpan.FromSeconds(15), cancellationToken)
                .ConfigureAwait(false);
            return session;
        }
        catch
        {
            await session.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<string> SelectSerialAsync(
        AdbClient adb,
        string? serial,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(serial))
        {
            return serial;
        }

        var devices = await adb.GetDevicesAsync(cancellationToken).ConfigureAwait(false);
        var usable = devices.FirstOrDefault(device => device.IsUsable);
        if (usable is null)
        {
            throw new InvalidOperationException(
                "No usable device. Connect USB, enable debugging and authorize this computer.");
        }

        return usable.Serial;
    }

    private static ScrcpyServerOptions CreateOptions(
        string? adbPath,
        string? server,
        int port,
        bool forward,
        bool video,
        bool audio)
    {
        return new ScrcpyServerOptions
        {
            AdbPath = adbPath,
            ServerJarPath = server,
            Port = port,
            TunnelForward = forward,
            Video = video,
            Audio = audio,
            Control = true,
            StayAwake = true,
        };
    }

    private static int ToPixel(double normalized, int size)
    {
        var value = Math.Clamp(normalized, 0, 1) * (size - 1);
        return (int)Math.Round(value);
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static string? Positional(string[] args, int index)
    {
        return args.Length > index && !args[index].StartsWith('-') ? args[index] : null;
    }

    private static bool HasFlag(string[] args, string name)
    {
        return args.Any(argument => string.Equals(argument, name, StringComparison.OrdinalIgnoreCase));
    }

    private static double GetDouble(string[] args, string name, double fallback)
    {
        var value = GetOption(args, name);
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            ? result
            : fallback;
    }

    private static void PrintHelp()
    {
        Console.WriteLine(
            """
            Joruvo CLI (protocol, input probe, wireless adb)

            Usage:
              joruvo devices [--adb <path>] [--mdns]
              joruvo connect <host[:port]> [--adb <path>]
              joruvo pair <host:port> <pairing-code> [--adb <path>]
              joruvo disconnect [host[:port]] [--adb <path>]
              joruvo tcpip [--serial <serial>] [--port 5555] [--adb <path>]
              joruvo probe   [--serial <serial>] [--duration 10] [--no-audio] [--forward]
                                [--server <jar>] [--port 27183]
              joruvo tap     [--x 0.5] [--y 0.5] [--duration 60] [--serial <serial>] ...
              joruvo swipe   [--x1 0.2] [--y1 0.8] [--x2 0.2] [--y2 0.6]
                                [--duration 300] [--serial <serial>] ...
              joruvo key     --code BACK [--serial <serial>] ...
              joruvo keymap  [profile.json | directory]
              joruvo deps    [--check] [--force] [--source auto|official]
                                [--kind adb,ffmpeg,scrcpy-server]

            Dependencies:
              adb, scrcpy-server and the FFmpeg shared DLLs are downloaded into the per-user
              dependency folder (%LOCALAPPDATA%\Joruvo\deps; override with JORUVO_DEPS).
              Nothing is installed system-wide. The app downloads missing pieces at startup;
              use `deps` for scripts/CI or to repair an installation.

              --source auto (default) tries the domestic mirrors first and falls back to the
              official Google/GitHub endpoints; --source official uses only the official ones.
              JORUVO_DEP_SOURCE overrides the setting for one process.

            Wireless:
              Android 11+: enable "Wireless debugging", pair once with the pairing code, then connect
              to the separate connect port shown on that screen. Or keep USB connected and run
              `tcpip` to switch adbd to TCP on port 5555, then connect to the phone's Wi-Fi address.

            Coordinates are normalized 0..1 relative to the current video frame.
            The default tunnel is `adb reverse`; pass --forward to use `adb forward`.
            """);
    }
}
