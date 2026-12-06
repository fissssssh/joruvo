using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Joruvo.Core;
using Joruvo.Core.Adb;
using Joruvo.Core.Protocol;
using Joruvo.Core.Session;
using Joruvo.Input;

namespace Joruvo.Probe;

/// <summary>
/// M0 input probe: connects to the phone, drains the video stream for the frame size, and maps
/// right-button mouse movement to touch drags (relative look control).
/// </summary>
public partial class MainWindow : Window
{
    private readonly List<string> _log = [];
    private readonly DispatcherTimer _statusTimer;
    private readonly System.Threading.Timer _flushTimer;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _logPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Joruvo",
        "probe.log");

    private ScrcpySession? _session;
    private MouseLookController? _look;
    private RawMouseInput? _raw;
    private PixelSize _screen;
    private string? _error;
    private string _state = "init";
    private bool _rawRegistered;
    private long _rawMoves;
    private long _rightDowns;

    public MainWindow()
    {
        InitializeComponent();
        _statusTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(250),
            DispatcherPriority.Background,
            (_, _) => UpdateStatus(),
            Dispatcher);
        _flushTimer = new System.Threading.Timer(
            _ =>
            {
                try
                {
                    _look?.Flush();
                }
                catch
                {
                    // The probe may be shutting down.
                }
            },
            null,
            TimeSpan.FromMilliseconds(8),
            TimeSpan.FromMilliseconds(8));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Activate();
        Focus();
        Keyboard.Focus(this);
        NativeMethods.timeBeginPeriod(1);
        AppendLog("probe started");
        AppendLog("log file: " + _logPath);

        try
        {
            _raw = new RawMouseInput(this);
            _raw.MouseMoved += OnRawMouseMoved;
            _raw.RightButtonDown += StartLook;
            _raw.RightButtonUp += StopLook;
            _rawRegistered = true;
            AppendLog("raw input registered");
        }
        catch (Exception ex)
        {
            _error = "raw input: " + ex.Message;
            AppendLog("raw input failed: " + ex.Message);
        }

        _statusTimer.Start();
        await ConnectAsync().ConfigureAwait(true);
    }

    private async Task ConnectAsync()
    {
        try
        {
            _state = "connecting";
            _error = null;

            var adb = new AdbClient(GetArg("--adb"));
            AppendLog("adb: " + adb.AdbPath);

            var serial = GetArg("--serial");
            if (string.IsNullOrWhiteSpace(serial))
            {
                var devices = await adb.GetDevicesAsync(_cts.Token).ConfigureAwait(true);
                serial = devices.FirstOrDefault(device => device.IsUsable)?.Serial
                    ?? throw new InvalidOperationException(
                        "No usable device. Connect USB, enable debugging and authorize this computer.");
            }

            AppendLog("serial: " + serial);

            var options = new ScrcpyServerOptions
            {
                AdbPath = GetArg("--adb"),
                ServerJarPath = GetArg("--server"),
                TunnelForward = HasArg("--forward"),
                Video = true,
                Audio = !HasArg("--no-audio"),
                Control = true,
                StayAwake = true,
                MaxSize = (int)GetDoubleArg("--max-size", 1920),
                VideoBitRate = (int)GetDoubleArg("--bitrate", 8_000_000),
            };

            AppendLog("server jar: " + (options.ServerJarPath ?? "(auto)"));
            _session = await ScrcpySession.ConnectAsync(
                serial,
                options,
                line => PostToUi(() => AppendLog(line)),
                _cts.Token).ConfigureAwait(true);

            _state = "connected";
            _session.VideoSessionChanged += session =>
                PostToUi(() => OnVideoSession(session));
            _session.Faulted += exception =>
                PostToUi(() =>
                {
                    _error = exception.Message;
                    AppendLog("fault: " + exception.Message);
                });

            _session.StartPumps(_cts.Token);
            var video = await _session.WaitForVideoSessionAsync(TimeSpan.FromSeconds(15), _cts.Token)
                .ConfigureAwait(true);
            OnVideoSession(video);

            if (_session.Control is null)
            {
                throw new InvalidOperationException("The control channel is disabled.");
            }

            _look = new MouseLookController(new ControlChannelTouchSink(_session.Control), new MouseLookOptions
            {
                Sensitivity = GetDoubleArg("--sensitivity", 1.0),
                CenterX = GetDoubleArg("--center-x", 0.50),
                CenterY = GetDoubleArg("--center-y", 0.5),
                RadiusX = GetDoubleArg("--radius-x", 0.20),
                RadiusY = GetDoubleArg("--radius-y", 0.26),
                PointerId = (int)GetDoubleArg("--pointer", 0),
                Mode = ParseMode(GetArg("--mode")),
            });
            _look.SetScreen(_screen);
            AppendLog($"look ready: {_screen.Width}x{_screen.Height}, pointer {_look.Options.PointerId}");
        }
        catch (Exception ex)
        {
            _state = "error";
            _error = ex.Message;
            AppendLog("error: " + ex.Message);
        }
    }

    private void OnVideoSession(VideoSession session)
    {
        _screen = new PixelSize(session.Width, session.Height);
        _look?.SetScreen(_screen);
        AppendLog($"video session {_screen.Width}x{_screen.Height}");
    }

    private void StartLook()
    {
        _rightDowns++;
        AppendLog("right down");

        if (_look is null)
        {
            _error = "not connected yet; press T to test touch injection";
            AppendLog("look skipped: not ready");
            return;
        }

        try
        {
            _look.Activate();
            _error = null;
            Mouse.OverrideCursor = Cursors.None;
            ClipCursorToWindow();
        }
        catch (Exception ex)
        {
            _error = ex.Message;
            AppendLog("look failed: " + ex.Message);
        }
    }

    private void StopLook()
    {
        try
        {
            if (_look?.IsActive == true)
            {
                AppendLog("right up");
            }

            _look?.Deactivate();
            Mouse.OverrideCursor = null;
            NativeMethods.ClipCursor(IntPtr.Zero);
        }
        catch (Exception ex)
        {
            AppendLog("stop look error: " + ex.Message);
        }
    }

    private void OnRawMouseMoved(int deltaX, int deltaY)
    {
        _rawMoves++;
        if (_look is not { IsActive: true })
        {
            return;
        }

        _look.AddDelta(deltaX, deltaY);
    }

    private async void TestTap()
    {
        var control = _session?.Control;
        if (control is null || !_screen.IsValid)
        {
            _error = "control/video not ready";
            AppendLog("test tap skipped");
            return;
        }

        try
        {
            var x = _screen.Width / 2;
            var y = _screen.Height / 2;
            AppendLog($"test tap -> {x},{y}");
            control.TouchDown(0, x, y, _screen.Width, _screen.Height);
            await Task.Delay(60);
            control.TouchUp(0, x, y, _screen.Width, _screen.Height);
            await Task.Delay(120);
            _error = null;
        }
        catch (Exception ex)
        {
            _error = "tap: " + ex.Message;
            AppendLog("tap error: " + ex.Message);
        }
    }

    private async void TestSwipe()
    {
        var control = _session?.Control;
        if (control is null || !_screen.IsValid)
        {
            _error = "control/video not ready";
            AppendLog("test swipe skipped");
            return;
        }

        try
        {
            var x = (int)(_screen.Width * 0.72);
            var y = _screen.Height / 2;
            var endX = Math.Min(_screen.Width - 1, x + _screen.Width / 6);
            AppendLog($"test swipe {x},{y} -> {endX},{y}");
            control.TouchDown(0, x, y, _screen.Width, _screen.Height);
            for (var i = 1; i <= 15; i++)
            {
                var px = x + (endX - x) * i / 15;
                control.TouchMove(0, px, y, _screen.Width, _screen.Height);
                await Task.Delay(8);
            }

            control.TouchUp(0, endX, y, _screen.Width, _screen.Height);
            await Task.Delay(120);
            _error = null;
        }
        catch (Exception ex)
        {
            _error = "swipe: " + ex.Message;
            AppendLog("swipe error: " + ex.Message);
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
            case Key.F1:
                HelpText.Visibility = HelpText.Visibility == Visibility.Visible
                    ? Visibility.Collapsed
                    : Visibility.Visible;
                e.Handled = true;
                break;
            case Key.T:
                TestTap();
                e.Handled = true;
                break;
            case Key.G:
                TestSwipe();
                e.Handled = true;
                break;
            case Key.OemPlus:
            case Key.Add:
                if (_look is not null)
                {
                    _look.Options.Sensitivity = Math.Round(_look.Options.Sensitivity + 0.1, 2);
                }

                e.Handled = true;
                break;
            case Key.OemMinus:
            case Key.Subtract:
                if (_look is not null)
                {
                    _look.Options.Sensitivity = Math.Max(0.05, Math.Round(_look.Options.Sensitivity - 0.1, 2));
                }

                e.Handled = true;
                break;
            case Key.M:
                CycleMode();
                e.Handled = true;
                break;
            case Key.C:
                CycleCenter();
                e.Handled = true;
                break;
            case Key.R:
                CycleRadius();
                e.Handled = true;
                break;
        }
    }

    private void CycleMode()
    {
        if (_look is null)
        {
            return;
        }

        _look.Options.Mode = _look.Options.Mode switch
        {
            MouseLookMode.Recenter => MouseLookMode.Clamp,
            MouseLookMode.Clamp => MouseLookMode.Unbounded,
            _ => MouseLookMode.Recenter,
        };
        AppendLog("mode: " + _look.Options.Mode);
    }

    private void CycleCenter()
    {
        if (_look is null)
        {
            return;
        }

        var centers = new (double X, double Y)[]
        {
            (0.50, 0.50),
            (0.60, 0.50),
            (0.72, 0.50),
            (0.80, 0.50),
        };

        var index = Array.FindIndex(centers, c => Math.Abs(c.X - _look.Options.CenterX) < 0.001 &&
                                                   Math.Abs(c.Y - _look.Options.CenterY) < 0.001);
        var next = centers[(index + 1) % centers.Length];
        _look.Options.CenterX = next.X;
        _look.Options.CenterY = next.Y;
        _look.SetScreen(_screen);
        AppendLog($"center: {next.X:0.00},{next.Y:0.00}");
    }

    private void CycleRadius()
    {
        if (_look is null)
        {
            return;
        }

        var radii = new (double X, double Y)[]
        {
            (0.16, 0.22),
            (0.20, 0.26),
            (0.24, 0.30),
            (0.28, 0.34),
        };

        var index = Array.FindIndex(radii, r => Math.Abs(r.X - _look.Options.RadiusX) < 0.001 &&
                                                Math.Abs(r.Y - _look.Options.RadiusY) < 0.001);
        var next = radii[(index + 1) % radii.Length];
        _look.Options.RadiusX = next.X;
        _look.Options.RadiusY = next.Y;
        _look.SetScreen(_screen);
        AppendLog($"radius: {next.X:0.00},{next.Y:0.00}");
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        AppendLog("window deactivated");
        StopLook();
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        AppendLog("closing");
        _statusTimer.Stop();
        _flushTimer.Dispose();
        StopLook();
        _cts.Cancel();

        try
        {
            _raw?.Dispose();
        }
        catch (Exception ex)
        {
            AppendLog("raw dispose error: " + ex.Message);
        }

        try
        {
            _session?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Best effort.
        }

        NativeMethods.timeEndPeriod(1);
    }

    private void PostToUi(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        try
        {
            Dispatcher.BeginInvoke(action);
        }
        catch (InvalidOperationException)
        {
            // The window is closing.
        }
    }

    private void UpdateStatus()
    {
        var builder = new StringBuilder();
        builder.AppendLine("state: " + _state);

        if (_session is null)
        {
            builder.AppendLine("device: -");
        }
        else
        {
            var codec = _session.Video is null ? "-" : CodecIds.Name(_session.Video.Codec);
            builder.AppendLine(
                $"device: {_session.DeviceName}   video: {_screen.Width}x{_screen.Height} {codec}");
        }

        builder.AppendLine(
            $"raw: {(_rawRegistered ? "registered" : "NOT registered")}   moves={_rawMoves}   rightDown={_rightDowns}");

        if (_session?.Control is { } control)
        {
            var error = control.LastError is null ? string.Empty : "  err=" + control.LastError;
            builder.AppendLine(
                $"control: queued={control.QueuedMessages} pending={control.PendingMessages} " +
                $"dropped={control.DroppedMessages} faulted={control.IsFaulted}{error}");
        }

        if (_look is not null)
        {
            builder.AppendLine(
                $"look: sensitivity={_look.Options.Sensitivity:0.00} mode={_look.Options.Mode} " +
                $"center={_look.Options.CenterX:0.00},{_look.Options.CenterY:0.00} " +
                $"radius={_look.Options.RadiusX:0.00},{_look.Options.RadiusY:0.00} " +
                $"pointer={_look.Options.PointerId} recenter={_look.RecenterCount} active={_look.IsActive}");
        }

        StatusText.Text = builder.ToString();
        ErrorText.Text = _error is null ? string.Empty : "ERROR: " + _error;
        LogText.Text = string.Join(Environment.NewLine, _log.TakeLast(6));
    }

    private void AppendLog(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {message}";
        _log.Add(line);
        if (_log.Count > 40)
        {
            _log.RemoveRange(0, _log.Count - 40);
        }

        try
        {
            var directory = Path.GetDirectoryName(_logPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.AppendAllText(_logPath, line + Environment.NewLine);
        }
        catch
        {
            // Logging must never break the probe.
        }
    }

    private void ClipCursorToWindow()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (!NativeMethods.GetClientRect(handle, out var client))
        {
            return;
        }

        var topLeft = new NativeMethods.POINT { X = client.Left, Y = client.Top };
        var bottomRight = new NativeMethods.POINT { X = client.Right, Y = client.Bottom };
        if (!NativeMethods.ClientToScreen(handle, ref topLeft) ||
            !NativeMethods.ClientToScreen(handle, ref bottomRight))
        {
            return;
        }

        var rect = new NativeMethods.RECT
        {
            Left = topLeft.X,
            Top = topLeft.Y,
            Right = bottomRight.X,
            Bottom = bottomRight.Y,
        };
        NativeMethods.ClipCursor(ref rect);
    }

    private static MouseLookMode ParseMode(string? value)
    {
        return Enum.TryParse<MouseLookMode>(value, ignoreCase: true, out var mode)
            ? mode
            : MouseLookMode.Recenter;
    }

    private string? GetArg(string name)
    {
        var args = Environment.GetCommandLineArgs();
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private bool HasArg(string name)
    {
        return Environment.GetCommandLineArgs()
            .Any(argument => string.Equals(argument, name, StringComparison.OrdinalIgnoreCase));
    }

    private double GetDoubleArg(string name, double fallback)
    {
        var value = GetArg(name);
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result)
            ? result
            : fallback;
    }
}
