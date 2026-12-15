using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Joruvo.Core.Adb;
using Joruvo.Core.Media;
using Joruvo.Core.Protocol;
using Joruvo.Core.Session;
using Joruvo.Input;
using Joruvo.Media;

namespace Joruvo.App;

internal enum MirrorConnectionPhase
{
    Connecting,
    Streaming,
    Reconnecting,
    WaitingForDevice,
    Failed,
    Stopped,
}

internal readonly record struct MirrorConnectionStatus(
    MirrorConnectionPhase Phase,
    string Message,
    int Attempt = 0,
    TimeSpan? RetryIn = null);

/// <summary>Why the virtual touch screen cannot be used for the current device session.</summary>
internal enum UhidAvailability
{
    Available,
    UnsupportedAndroid,
    DeviceMissing,
    DeviceAccessDenied,
    Unknown,
}

/// <summary>
/// Result of the one-shot adb probe run before attaching input. The probe also carries the display
/// rotation so the UHID coordinate mapping can start correctly on the first session.
/// </summary>
internal readonly record struct MirrorSessionProbeResult(
    UhidAvailability UhidStatus,
    int ApiLevel,
    int RotationDegrees,
    bool RotationKnown,
    string Detail)
{
    public bool IsUhidAvailable => UhidStatus == UhidAvailability.Available;

    public string DescribeUhidStatus() => UhidStatus switch
    {
        UhidAvailability.Available => "设备支持虚拟触摸屏",
        UhidAvailability.UnsupportedAndroid =>
            $"Android API {ApiLevel} 低于 27（需要 Android 8.1+）",
        UhidAvailability.DeviceMissing => "设备没有 /dev/uhid",
        UhidAvailability.DeviceAccessDenied => "没有权限打开 /dev/uhid",
        _ => string.IsNullOrWhiteSpace(Detail)
            ? "无法确认设备是否支持虚拟触摸屏"
            : Detail,
    };

    public static MirrorSessionProbeResult ProbeFailed(string detail) =>
        new(UhidAvailability.Unknown, 0, 0, false, detail);
}

/// <summary>
/// Parses the compact shell output used before attaching input:
/// <c>sdk=...</c>, <c>uhid=ok|denied|missing</c> and the current display rotation.
/// Kept pure so the fallback decision can be tested without a device.
/// </summary>
internal static class MirrorSessionProbe
{
    public const int MinimumUhidApiLevel = 27;

    public const string Command =
        "echo sdk=$(getprop ro.build.version.sdk); " +
        "if [ -e /dev/uhid ]; then " +
        "if [ -r /dev/uhid ] && [ -w /dev/uhid ]; then echo uhid=ok; else echo uhid=denied; fi; " +
        "else echo uhid=missing; fi; " +
        DisplayRotationProbe.Command;

    private static readonly Regex SdkPattern = new(@"sdk=(\d+)", RegexOptions.CultureInvariant);

    public static MirrorSessionProbeResult Parse(string? output)
    {
        var text = output ?? string.Empty;
        var api = ParseApiLevel(text);
        var status = ParseUhidStatus(text, api);
        var rotationKnown = DisplayRotationProbe.TryParse(text, out var rotation);
        return new MirrorSessionProbeResult(
            status,
            api ?? 0,
            rotationKnown ? rotation : 0,
            rotationKnown,
            string.Empty);
    }

    private static int? ParseApiLevel(string output)
    {
        var match = SdkPattern.Match(output);
        return match.Success &&
               int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var api)
            ? api
            : null;
    }

    private static UhidAvailability ParseUhidStatus(string output, int? api)
    {
        if (api is int level && level < MinimumUhidApiLevel)
        {
            return UhidAvailability.UnsupportedAndroid;
        }

        if (output.Contains("uhid=ok", StringComparison.OrdinalIgnoreCase))
        {
            // Without a readable API level the 8.1+ requirement cannot be confirmed.
            return api is null ? UhidAvailability.Unknown : UhidAvailability.Available;
        }

        if (output.Contains("uhid=missing", StringComparison.OrdinalIgnoreCase))
        {
            return UhidAvailability.DeviceMissing;
        }

        if (output.Contains("uhid=denied", StringComparison.OrdinalIgnoreCase))
        {
            return UhidAvailability.DeviceAccessDenied;
        }

        return UhidAvailability.Unknown;
    }
}

/// <summary>Reads the current display rotation (Surface.ROTATION_*) from dumpsys output.</summary>
internal static class DisplayRotationProbe
{
    public const string Command =
        "dumpsys input | grep -E 'SurfaceOrientation' || " +
        "dumpsys display | grep -E 'mCurrentOrientation' || true";

    private static readonly Regex SurfaceOrientationPattern =
        new(@"SurfaceOrientation\s*:\s*([0-3])", RegexOptions.CultureInvariant);

    private static readonly Regex CurrentOrientationPattern =
        new(@"mCurrentOrientation\s*=\s*([0-3])", RegexOptions.CultureInvariant);

    public static bool TryParse(string? output, out int degrees)
    {
        degrees = 0;
        if (string.IsNullOrEmpty(output))
        {
            return false;
        }

        var match = SurfaceOrientationPattern.Match(output);
        if (!match.Success)
        {
            match = CurrentOrientationPattern.Match(output);
        }

        if (!match.Success ||
            !int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rotation))
        {
            return false;
        }

        degrees = rotation switch
        {
            1 => 90,
            2 => 180,
            3 => 270,
            _ => 0,
        };
        return true;
    }
}

/// <summary>Confirms that the UHID device appeared in Android's input device list.</summary>
internal static class UhidDeviceProbe
{
    public const string Command =
        "dumpsys input | grep -i '" + UhidTouchDevice.DeviceName + "' || true";

    public static bool ContainsDevice(string? output) =>
        !string.IsNullOrWhiteSpace(output) &&
        output.Contains(UhidTouchDevice.DeviceName, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Owns one device mirror session and its self-healing loop: connect, decode/play, watch for
/// EOF/fault/server exit, wait for the device to come back, reconnect with capped exponential
/// backoff. UI-independent except for the events, so the reconnect policy stays testable.
/// </summary>
internal sealed class MirrorConnection : IAsyncDisposable
{
    private readonly IVideoPresenter _presenter;
    private readonly AppOptions _appOptions;
    private readonly string _adbPath;
    private readonly string? _deviceLabel;
    private readonly Action<string> _log;
    private readonly ReconnectPolicy _policy;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly AdbClient _adb;

    private EffectiveMirrorOptions _effective;
    private string? _serial;
    private Task? _runTask;
    private TaskCompletionSource<Exception?>? _disconnect;
    private ScrcpySession? _session;
    private VideoPlayer? _player;
    private AudioPlayer? _audio;
    private IVideoPacketSource? _source;
    private Stream? _recordingStream;
    private int _recordingIndex;
    private volatile bool _restartRequested;
    private volatile bool _aborted;
    private int _deviceProbeFailures;
    private bool _disposed;

    public MirrorConnection(
        IVideoPresenter presenter,
        AppOptions appOptions,
        string? serial,
        string? deviceLabel,
        string adbPath,
        EffectiveMirrorOptions effective,
        Action<string> log,
        ReconnectPolicy? policy = null)
    {
        _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
        _appOptions = appOptions ?? throw new ArgumentNullException(nameof(appOptions));
        _serial = serial;
        _deviceLabel = deviceLabel;
        _adbPath = adbPath;
        _effective = effective ?? throw new ArgumentNullException(nameof(effective));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _policy = policy ?? ReconnectPolicy.Default;
        _adb = new AdbClient(adbPath);
    }

    public EffectiveMirrorOptions Effective => _effective;

    public VideoStatistics? VideoStatistics => _player?.Statistics;

    public VideoCodec? VideoCodec => _player?.Codec;

    public AudioStatistics? AudioStatistics => _audio?.Statistics;

    public AudioPlayer? Audio => _audio;

    /// <summary>Live control channel for the current session, or null while connecting/disconnected.</summary>
    public ControlChannel? Control { get; private set; }

    public double VideoArrivalOffsetMs => _player?.ArrivalOffsetMs ?? double.NaN;

    public string? DeviceName { get; private set; }

    public string? ActiveSerial => _serial;

    public bool AudioUnavailable { get; private set; }

    public bool IsStreaming => _session is not null && _player is not null;

    public event Action<MirrorConnectionStatus>? StatusChanged;

    public event Action<VideoSession>? VideoSessionChanged;

    public event Action<string>? Connected;

    public event Action<Exception>? Fatal;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_runTask is not null)
        {
            throw new InvalidOperationException("The connection has already been started.");
        }

        _runTask = Task.Run(RunAsync, CancellationToken.None);
    }

    /// <summary>
    /// Applies new effective options. Local audio settings are applied immediately; stream/
    /// decoder changes restart the device session without closing the window.
    /// </summary>
    public void ApplyOptions(EffectiveMirrorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _effective = options;
        _audio?.ApplyPlaybackSettings(options.AudioBufferMs, options.VolumePercent, options.Muted);
        _restartRequested = true;

        // Wake a session that is currently streaming; if we are connecting/waiting the loop checks
        // the flag at its next boundary.
        var disconnect = _disconnect;
        disconnect?.TrySetException(new RestartRequestedException());
    }

    public void ApplyPlaybackSettings(int bufferMs, int volumePercent, bool muted)
    {
        _audio?.ApplyPlaybackSettings(bufferMs, volumePercent, muted);
    }

    /// <summary>Stops reconnecting for good (used when presentation is broken, e.g. device lost).</summary>
    public void Abort()
    {
        _aborted = true;
        _lifetime.Cancel();
    }

    private async Task RunAsync()
    {
        var attempt = 0;
        var firstAttempt = true;
        try
        {
            while (!_lifetime.IsCancellationRequested && !_aborted)
            {
                if (_restartRequested)
                {
                    _restartRequested = false;
                    attempt = 0;
                }

                if (attempt > 0)
                {
                    var delay = _policy.GetDelay(attempt);
                    SetStatus(
                        MirrorConnectionPhase.Reconnecting,
                        $"连接中断，{delay.TotalSeconds:0.0} 秒后重连（第 {attempt} 次）",
                        attempt,
                        delay);
                    if (!await WaitForDeviceAsync(delay, _lifetime.Token).ConfigureAwait(false))
                    {
                        continue;
                    }
                }
                else
                {
                    SetStatus(
                        MirrorConnectionPhase.Connecting,
                        firstAttempt ? "正在连接设备…" : "正在重新连接…");
                }

                try
                {
                    await ConnectOnceAsync(_lifetime.Token).ConfigureAwait(false);
                    firstAttempt = false;
                    attempt = 0;
                    SetStatus(MirrorConnectionPhase.Streaming, "已连接");
                    var failure = await WaitForDisconnectAsync(_lifetime.Token).ConfigureAwait(false);
                    _log(failure is null ? "session ended" : "session lost: " + failure.Message);
                    attempt = 1;
                    SetStatus(
                        MirrorConnectionPhase.Reconnecting,
                        $"连接中断，{_policy.GetDelay(attempt).TotalSeconds:0.0} 秒后重连（第 {attempt} 次）",
                        attempt,
                        _policy.GetDelay(attempt));
                    await CleanupSessionAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
                {
                    break;
                }
                catch (RestartRequestedException)
                {
                    _log("applying new settings; restarting session");
                    await CleanupSessionAsync().ConfigureAwait(false);
                    attempt = 0;
                }
                catch (Exception ex)
                {
                    await CleanupSessionAsync().ConfigureAwait(false);
                    if (firstAttempt)
                    {
                        SetStatus(MirrorConnectionPhase.Failed, ex.Message);
                        Fatal?.Invoke(ex);
                        break;
                    }

                    attempt++;
                    if (!_policy.ShouldRetry(attempt))
                    {
                        SetStatus(MirrorConnectionPhase.Failed, ex.Message);
                        Fatal?.Invoke(ex);
                        break;
                    }

                    _log($"reconnect failed ({attempt}): {ex.Message}");
                }
            }
        }
        finally
        {
            await CleanupSessionAsync().ConfigureAwait(false);
            SetStatus(MirrorConnectionPhase.Stopped, "已停止");
        }
    }

    private async Task ConnectOnceAsync(CancellationToken cancellationToken)
    {
        var effective = _effective;
        var serial = _serial ??= await ResolveSerialAsync(cancellationToken).ConfigureAwait(false);
        var serverOptions = effective.CreateServerOptions(_adbPath, _appOptions.ServerPath);
        var recording = OpenRecording();

        ScrcpySession session;
        try
        {
            session = await ScrcpySession.ConnectAsync(
                serial,
                serverOptions,
                line => _log(line),
                cancellationToken,
                recording).ConfigureAwait(false);
        }
        catch
        {
            recording?.Dispose();
            throw;
        }

        var disconnect = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _disconnect = disconnect;
        _session = session;
        _recordingStream = recording;
        Control = session.Control;

        session.Faulted += exception =>
        {
            if (ReferenceEquals(_disconnect, disconnect))
            {
                disconnect.TrySetResult(exception);
            }
        };

        if (session.Control is null)
        {
            _log("control: disabled by settings");
        }
        else
        {
            _log("control: ready");
        }

        if (session.Server is not null)
        {
            var server = session.Server;
            server.Exited += code =>
            {
                if (ReferenceEquals(_disconnect, disconnect))
                {
                    disconnect.TrySetResult(new IOException($"scrcpy-server exited with code {code}."));
                }
            };
        }

        if (session.Video is null)
        {
            throw new InvalidOperationException("设备没有提供视频流。");
        }

        var player = new VideoPlayer(_presenter, new VideoDecodeOptions
        {
            PreferHardware = !effective.SoftwareDecode,
            FfmpegPath = _appOptions.FfmpegPath,
        });
        player.Log += line => _log(line);
        player.Faulted += exception =>
        {
            if (ReferenceEquals(_player, player) && ReferenceEquals(_disconnect, disconnect))
            {
                disconnect.TrySetResult(exception);
            }
        };
        player.Ended += () =>
        {
            if (ReferenceEquals(_player, player) && ReferenceEquals(_disconnect, disconnect))
            {
                disconnect.TrySetResult(null);
            }
        };
        player.VideoSizeChanged += videoSession =>
        {
            if (ReferenceEquals(_player, player))
            {
                VideoSessionChanged?.Invoke(videoSession);
            }
        };

        _player = player;
        var source = new StreamVideoSource(session.Video);
        _source = source;
        player.Start(source);

        if (session.Audio is not null)
        {
            AudioUnavailable = false;
            var audio = new AudioPlayer(
                session.Audio,
                new AudioPlayerOptions
                {
                    BufferTargetMs = effective.AudioBufferMs,
                    VolumePercent = effective.VolumePercent,
                    Muted = effective.Muted,
                });
            audio.Log += line => _log(line);
            audio.Faulted += exception => _log("audio: " + exception.Message);
            _audio = audio;
            audio.Start(cancellationToken);
        }
        else
        {
            AudioUnavailable = effective.Audio;
            if (AudioUnavailable)
            {
                _log("audio: device did not provide an audio stream (Android 11+ required)");
            }
        }

        DeviceName = string.IsNullOrWhiteSpace(_deviceLabel) ? session.DeviceName : _deviceLabel;
        _log("connected: " + session.DeviceName);
        Connected?.Invoke(DeviceName!);

        if (_restartRequested || _aborted)
        {
            throw new RestartRequestedException();
        }
    }

    private async Task<Exception?> WaitForDisconnectAsync(CancellationToken cancellationToken)
    {
        var disconnect = _disconnect ?? throw new InvalidOperationException("Not connected.");
        return await disconnect.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Waits out the backoff delay, then keeps polling adb until the target device is usable.
    /// Returns false when a settings restart interrupted the wait.
    /// </summary>
    private async Task<bool> WaitForDeviceAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(start) < delay)
        {
            if (_restartRequested)
            {
                return false;
            }

            await Task.Delay(100, cancellationToken).ConfigureAwait(false);
        }

        var probe = 0;
        while (true)
        {
            if (_restartRequested)
            {
                return false;
            }

            try
            {
                var devices = await _adb.GetDevicesAsync(cancellationToken).ConfigureAwait(false);
                _deviceProbeFailures = 0;
                var target = FindDevice(devices);
                if (target is { IsUsable: true })
                {
                    return true;
                }

                var message = target?.State switch
                {
                    AdbDeviceState.Unauthorized => "设备未授权，请在手机上允许 USB 调试",
                    AdbDeviceState.Offline => "设备离线，等待恢复…",
                    AdbDeviceState.NoPermissions => "没有权限访问设备，请重新插拔 USB 数据线",
                    _ => "设备已断开，等待重新连接…",
                };
                SetStatus(MirrorConnectionPhase.WaitingForDevice, message);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // adb can be unavailable for a while (server restart); do not log every second.
                if (_deviceProbeFailures++ % 10 == 0)
                {
                    _log("device probe failed: " + ex.Message);
                }
            }

            // A wireless serial might be listed as "disconnected": try adb connect periodically.
            if (probe++ % 5 == 0 && IsWirelessSerial(_serial))
            {
                try
                {
                    await _adb.ConnectAsync(_serial!, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log("adb connect failed: " + ex.Message);
                }
            }

            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
        }
    }

    private AdbDevice? FindDevice(IReadOnlyList<AdbDevice> devices)
    {
        if (string.IsNullOrWhiteSpace(_serial))
        {
            return devices.FirstOrDefault(device => device.IsUsable);
        }

        return devices.FirstOrDefault(device =>
            string.Equals(device.Serial, _serial, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<string> ResolveSerialAsync(CancellationToken cancellationToken)
    {
        var devices = await _adb.GetDevicesAsync(cancellationToken).ConfigureAwait(false);
        var serial = devices.FirstOrDefault(device => device.IsUsable)?.Serial;
        if (string.IsNullOrWhiteSpace(serial))
        {
            throw new NoDeviceException(
                "没有检测到可用的 Android 设备。请用 USB 连接手机并开启 USB 调试，或使用无线调试。");
        }

        _serial = serial;
        _log("serial: " + serial);
        return serial;
    }

    private Stream? OpenRecording()
    {
        if (string.IsNullOrWhiteSpace(_appOptions.RecordPath))
        {
            return null;
        }

        var basePath = _appOptions.RecordPath;
        var path = RecordingPaths.ForSession(basePath, _recordingIndex++);
        var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, bufferSize: 1 << 20);
        _log("recording -> " + path);
        return stream;
    }

    private async Task CleanupSessionAsync()
    {
        var session = _session;
        var player = _player;
        var audio = _audio;
        var source = _source;
        var recording = _recordingStream;

        _session = null;
        _player = null;
        _audio = null;
        _source = null;
        _recordingStream = null;
        _disconnect = null;
        Control = null;

        // Mark the readers as stopping before the sockets are closed, so their I/O errors are
        // treated as normal shutdown instead of decode faults that trigger another reconnect.
        player?.RequestStop();
        audio?.RequestStop();

        // Closing the session sockets first unblocks the reader threads, so player disposal does
        // not have to wait for its full timeout after a network drop.
        if (session is not null)
        {
            try
            {
                await session.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Best effort.
            }
        }

        if (audio is not null)
        {
            try
            {
                await audio.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Best effort.
            }
        }

        if (player is not null)
        {
            try
            {
                await player.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Best effort.
            }
        }

        if (source is IAsyncDisposable disposable)
        {
            try
            {
                await disposable.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Best effort.
            }
        }

        try
        {
            recording?.Dispose();
        }
        catch
        {
            // Best effort.
        }
    }

    private void SetStatus(
        MirrorConnectionPhase phase,
        string message,
        int attempt = 0,
        TimeSpan? retryIn = null)
    {
        StatusChanged?.Invoke(new MirrorConnectionStatus(phase, message, attempt, retryIn));
    }

    private static bool IsWirelessSerial(string? serial)
    {
        // adb connect accepts host:port only; mDNS serials recover through adb's own discovery.
        return !string.IsNullOrWhiteSpace(serial) && serial.Contains(':');
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetime.Cancel();

        var task = _runTask;
        _runTask = null;
        if (task is not null)
        {
            try
            {
                await task.WaitAsync(TimeSpan.FromSeconds(8)).ConfigureAwait(false);
            }
            catch
            {
                // Best effort; the session may be blocked in native decode.
            }
        }

        await CleanupSessionAsync().ConfigureAwait(false);
        _lifetime.Dispose();
    }

    private sealed class RestartRequestedException : Exception;
}
