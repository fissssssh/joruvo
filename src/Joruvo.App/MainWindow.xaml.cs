using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Joruvo.App.Interop;
using Joruvo.Core.Adb;
using Joruvo.Core.Media;
using Joruvo.Core.Protocol;
using Joruvo.Core.Session;
using Joruvo.Input;
using Joruvo.Keymap;
using Joruvo.Media;
using Path = System.IO.Path;

namespace Joruvo.App;

/// <summary>
/// Mirror window: connects to one device (or replays a recording), decodes through FFmpeg/D3D11VA
/// and presents frames with D3DImage. Errors are shown as one actionable card; the log is opt-in.
/// </summary>
public partial class MainWindow : Window
{
    private const int WmClipboardUpdate = 0x031D;
    private const int WmSetFocus = 0x0007;
    private const int WmInputLangChange = 0x0051;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int WmImeStartComposition = 0x010D;
    private const int WmImeEndComposition = 0x010E;
    private const int WmImeComposition = 0x010F;
    private const int WmImeSetContext = 0x0281;
    private const int WmImeNotify = 0x0282;
    private const int WmImeChar = 0x0286;
    private const int WmImeRequest = 0x0288;

    /// <summary>
    /// Single help line at the bottom of the mirror (M6.10/M6.11). Only shortcuts that are actually
    /// used day to day: help/log/settings/fullscreen, text input, toolbar and the keymap editor.
    /// Alt+H is the only remaining HUD shortcut; Alt+M/S, single-key H/M/S and Ctrl+Shift+O were
    /// removed, and "right-button look" is no longer part of the app-level input fallback.
    /// </summary>
    private const string ShortcutHint =
        "F1 帮助 · F2 日志 · F3 设置 · F11 全屏 · Ctrl+Shift+E 键位编辑 · Ctrl+Shift+T 工具栏 · Ctrl+Shift+V 发送文本";

    // Two glyphs for the single display-power toggle; the button shows the current state and its
    // tooltip names the next action.
    private const string DisplayOnIconData =
        "M 4,4 L 20,4 L 20,16 L 4,16 Z M 9,20 L 15,20 M 12,16 L 12,20";

    private const string DisplayOffIconData =
        "M 4,4 L 20,4 L 20,16 L 4,16 Z M 9,20 L 15,20 M 12,16 L 12,20 M 4,20 L 20,4";

    private readonly AppOptions _options;
    private readonly AppSettings _settings;
    private readonly string? _serial;
    private readonly string _adbPath;
    private readonly string? _deviceLabel;
    private readonly List<string> _log = [];
    private readonly CancellationTokenSource _cts = new();
    private readonly DispatcherTimer _statusTimer;
    private readonly MirrorInput _input;
    private string _logPath;

    private IVideoPresenter? _presenter;
    private SwapChainVideoPresenter? _swapChainPresenter;
    private VideoPlayer? _player;
    private IVideoPacketSource? _source;
    private MirrorConnection? _connection;
    private string? _lastConnectionMessage;
    private EffectiveMirrorOptions _effective = null!;
    private HwndSource? _hwndSource;
    private DispatcherTimer? _toastTimer;
    private string _origin = "-";
    private bool _helpVisible;
    private bool _logVisible;
    private bool _shutdownStarted;
    private volatile bool _firstFrame;
    private bool _exitScheduled;
    private bool _hudVisible = true;
    private bool _keymapOverlayVisible;
    private bool _keymapEditing;
    private bool _textInputDialogOpen;
    private int _keymapEditorDialogDepth;
    private readonly KeymapEditLayer KeymapEditLayer;
    private readonly KeymapEditWindow _keymapEditWindow;
    private DispatcherTimer? _keymapPreviewTimer;
    private KeymapProfile? _keymapPreviewProfile;
    private string _keymapPreviewSource = "<editor>";
    private string? _keymapPreviewNotice;
    private IReadOnlyList<HudOverlayItem>? _hudOverlayItems;
    private CompiledProfile? _hudOverlayProfile;
    private bool _startupFullscreenApplied;
    private bool? _lastOverlayHidden;
    private (int Width, int Height) _lastHostSize;
    private long _lastHostSizeTimestamp;
    private string? _hudNotice;
    private long _hudNoticeTimestamp;
    private bool _shortcutStripVisible;
    private DispatcherTimer? _shortcutStripTimer;

    /// <summary>Scrim behind HUD elements only when they cover the video; letterbox bars need none.</summary>
    private static readonly Brush HudScrimBrush = CreateHudScrimBrush();

    // Input/toolbar state (M4).
    private readonly FrameworkElement[] _deviceItems;
    private bool _controlBarVisible;
    private double DockWidth => DeviceDock.Visibility == Visibility.Visible ? DeviceDock.Width : 0;
    private bool _displayOff;
    private DispatcherTimer? _controlBarHideTimer;
    private bool _clipboardListenerRegistered;
    private long _lastControlQueued;

    // Borderless fullscreen state.
    private bool _isFullscreen;
    private WindowStyle _savedWindowStyle;
    private ResizeMode _savedResizeMode;
    private Rect _savedWindowBounds;
    private bool _savedTopmost;
    private long _lastStatsTimestamp;
    private long _lastStatsPackets;
    private long _lastStatsDecoded;
    private long _lastStatsPresented;
    private long _lastHudTimestamp;
    private long _lastHudDecoded;
    private long _lastHudPresented;
    private double _hudDecodeFps;
    private double _hudPresentFps;

    /// <summary>Structured mirror-HUD data shared by the WPF and Direct2D renderers.</summary>
    private sealed record HudPresentation(
        string Origin,
        string? Mode,
        IReadOnlyList<HudMetric> Metrics);

    // Aspect fitting applies to the video surface, excluding the dock.
    private (int Width, int Height) _videoPixelSize;
    private double _videoAspect;
    private bool? _lastLandscape;
    private bool _applyingWindowGeometry;
    private bool _handlingStateChange;
    private bool _fitPending;
    private bool _fitAfterRestore;
    private bool _fitToWorkArea;
    private Rect _preFitBounds;

    // UHID touch injection: the rotation and attach generations prevent a slow adb probe from
    // applying its result to a newer session.
    private int _displayRotationDegrees;
    private int _inputAttachGeneration;
    private int _rotationProbeGeneration;

    public MainWindow(AppOptions options, string? serial, string adbPath, string? deviceLabel)
    {
        InitializeComponent();

        // The editor lives in its own transparent owned window: a WPF Popup is capped at 75% of
        // the monitor area and clipped the editor in fullscreen. The window is created up front so
        // the editor control exists for event wiring, but it stays hidden until edit mode starts.
        KeymapEditLayer = new global::Joruvo.App.KeymapEditLayer();
        _keymapEditWindow = new KeymapEditWindow(KeymapEditLayer);
        _keymapEditWindow.Deactivated += (_, _) => CheckEditorForeground();

        HintText.Text = ShortcutHint;
        _options = options;
        _settings = (Application.Current as App)?.Settings ?? new AppSettings();
        _serial = serial;
        _adbPath = adbPath;
        _deviceLabel = deviceLabel;
        _logPath = options.LogPath ?? AppPaths.DefaultLogFile;

        var label = deviceLabel ?? (options.File is null ? null : Path.GetFileName(options.File));
        Title = "Joruvo · " + (label ?? "投屏");

        _input = new MirrorInput(this, AppendLog, ReadForegroundPackageAsync);
        // Raw Input keyboard reports bypass TSF/IMM32 composition. Gate them like the WPF key
        // path: local shortcuts stay with the window, everything else goes to the keymap.
        _input.RawKeyboardAllowed = () => CanInjectInput;
        _input.RawKeyFilter = IsRawKeyboardLocalShortcut;
        _input.LookStateChanged += OnInputLookStateChanged;
        _input.KeymapNotice += OnKeymapNotice;
        KeymapEditLayer.Saved += OnKeymapEditLayerSaved;
        KeymapEditLayer.DoneRequested += TryExitKeymapEditMode;
        KeymapEditLayer.CancelRequested += () => ExitKeymapEditMode();
        KeymapEditLayer.ProfileChanged += OnKeymapEditProfileChanged;
        KeymapEditLayer.DialogOwner = this;
        KeymapEditLayer.DialogOpening += (_, _) => BeginKeymapEditDialog();
        KeymapEditLayer.DialogClosed += (_, _) => EndKeymapEditDialog();
        _deviceItems = ControlBarRail.Children.Cast<FrameworkElement>().ToArray();
        DeviceDock.SizeChanged += (_, _) => LayoutDeviceButtons();
        RootGrid.SizeChanged += (_, _) =>
        {
            UpdateInputSurface();
            UpdateHudLayout();
            UpdateKeymapEditorLayout();
            RefreshKeymapOverlayVisuals();
        };
        ControlBar.PlacementTarget = this;
        ControlBar.Placement = PlacementMode.Relative;

        _statusTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(500),
            DispatcherPriority.Background,
            (_, _) => UpdateStatus(),
            Dispatcher);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowTheme.Apply(this);
        if (PresentationSource.FromVisual(this) is HwndSource source)
        {
            _hwndSource = source;
            source.AddHook(WndProc);

            // Legacy IMM32 IMEs can rewrite WM_KEYDOWN to VK_PROCESSKEY (0xE5) even after the
            // context is detached. This thread-level preprocessor runs before TranslateMessage,
            // i.e. exactly when ImmGetVirtualKey can still recover the physical key; recover it,
            // inject it directly, and swallow the message so the IME never sees it.
            ComponentDispatcher.ThreadPreprocessMessage += OnThreadPreprocessMessage;

            // The mirror window is an input surface, not a text editor: detach the IME so keymap
            // triggers arrive as raw WM_KEYDOWN instead of composition text. TextInputWindow keeps
            // its own HWND and therefore keeps IME composition for sending Chinese text.
            ImeInterop.DisableForWindow(source.Handle);
            try
            {
                _clipboardListenerRegistered = AddClipboardFormatListener(source.Handle);
                if (!_clipboardListenerRegistered)
                {
                    AppendLog("clipboard listener registration failed; host -> device sync is disabled");
                }
            }
            catch (Exception ex)
            {
                AppendLog("clipboard listener unavailable: " + ex.Message);
            }
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Activate();
        AppendLog("Joruvo starting");
        AppendLog("log file: " + _logPath);
        _effective = EffectiveMirrorOptions.Resolve(_options, _settings);
        _hudVisible = _effective.ShowHud;
        _keymapOverlayVisible = _effective.ShowKeymapOverlay;
        _input.ApplyOptions(_effective);
        AppendLog(
            $"config: max_size={_effective.MaxSize} bitrate={_effective.VideoBitRate} " +
            $"max_fps={_effective.MaxFps:0.###} codec={_effective.VideoCodec} " +
            $"audio={_effective.Audio} ({_effective.AudioCodec}/{_effective.AudioSource}) " +
            $"tunnel={(_effective.TunnelForward ? "forward" : "reverse")} " +
            $"decode={(_effective.SoftwareDecode ? "software" : "hardware-preferred")} " +
            $"renderer={_effective.Renderer} vsync={_effective.VSync} fullscreen={_effective.StartFullscreen}");

        try
        {
            FfmpegRuntime.Initialize(_options.FfmpegPath);
            AppendLog($"ffmpeg {FfmpegRuntime.VersionInfo} @ {FfmpegRuntime.LibraryPath}");

            _presenter = CreatePresenter();
            WirePresenter(_presenter);
            RefreshKeymapOverlayVisuals();
            AppendLog($"gpu {_presenter.Graphics.AdapterName} (FL {_presenter.Graphics.FeatureLevel})");
            AppendLog($"renderer: {DescribeRenderer()} · hud={(_hudVisible ? "on" : "off")}");

            _statusTimer.Start();
            ScheduleSnapshot();
            ScheduleExit();

            if (!string.IsNullOrWhiteSpace(_options.File))
            {
                _player = new VideoPlayer(_presenter, new VideoDecodeOptions
                {
                    PreferHardware = !_effective.SoftwareDecode,
                    FfmpegPath = _options.FfmpegPath,
                });
                _player.Log += line => PostToUi(() => AppendLog(line));
                _player.Faulted += exception => PostToUi(() => ShowFatal("视频解码已中断", exception));
                _player.VideoSizeChanged += session =>
                    PostToUi(() => OnVideoSessionChanged(session));

                await PlayFileAsync(_options.File).ConfigureAwait(true);
            }
            else
            {
                StartDeviceConnection();
            }
        }
        catch (Exception ex)
        {
            ShowFatal(ex is NoDeviceException ? "未检测到设备" : "无法开始投屏", ex);
            ScheduleExit();
        }
    }

    private IVideoPresenter CreatePresenter()
    {
        if (string.Equals(_effective.Renderer, "d3dimage", StringComparison.OrdinalIgnoreCase))
        {
            return new D3DImageVideoPresenter();
        }

        try
        {
            var presenter = new SwapChainVideoPresenter(_effective.VSync);
            _swapChainPresenter = presenter;
            SetupSwapChainHost(presenter);
            return presenter;
        }
        catch (Exception ex)
        {
            AppendLog("swapchain unavailable: " + ex.Message + "; falling back to D3DImage");
            VideoHost.Visibility = Visibility.Collapsed;
            return new D3DImageVideoPresenter();
        }
    }

    private void WirePresenter(IVideoPresenter presenter)
    {
        presenter.Log = line => PostToUi(() => AppendLog(line));
        presenter.Faulted += exception =>
        {
            // A broken presentation surface cannot be repaired by reconnecting the device.
            _connection?.Abort();
            PostToUi(() => ShowFatal(
                "投屏已中断",
                exception,
                _swapChainPresenter is not null
                    ? "可在 设置 → 窗口与呈现 中把呈现方式改为 D3DImage，然后重新投屏。"
                    : null));
        };
        presenter.SnapshotSaved += path => PostToUi(() => AppendLog("snapshot -> " + path));
        presenter.SnapshotFailed += (path, exception) =>
            PostToUi(() => AppendLog($"snapshot {path} failed: {exception.Message}"));
        presenter.FramePresented += OnPresenterFramePresented;

        if (presenter is D3DImageVideoPresenter d3d)
        {
            VideoImage.Source = d3d.ImageSource;
            VideoImage.Visibility = Visibility.Visible;
            VideoHost.Visibility = Visibility.Collapsed;
            ApplyHudVisibility();
            return;
        }

        // Swap-chain mode: the HwndHost covers the whole window, so the WPF HUD/toast/hints are
        // replaced by the Direct2D HUD, and the native surface is hidden while an overlay is shown.
        VideoImage.Visibility = Visibility.Collapsed;
        HudLayer.Visibility = Visibility.Collapsed;
        Toast.Visibility = Visibility.Collapsed;
    }

    private void SetupSwapChainHost(SwapChainVideoPresenter presenter)
    {
        void Attach(IntPtr hwnd)
        {
            AppendLog($"video host: hwnd 0x{hwnd.ToInt64():X}");
            // The HwndHost child can receive focus/keys (and thus IME composition) on its own
            // HWND; detach its context too so forwarded keys are not swallowed.
            ImeInterop.DisableForWindow(hwnd);
            presenter.AttachWindow(hwnd);
            presenter.SetVisible(false);
            var (width, height) = VideoHost.GetClientSize();
            if (width > 0 && height > 0)
            {
                presenter.SetTargetSize(width, height);
            }
        }

        VideoHost.WindowCreated += Attach;
        if (VideoHost.WindowHandle != IntPtr.Zero)
        {
            // HwndHost can build its child window during the initial layout, before Loaded fires.
            Attach(VideoHost.WindowHandle);
        }

        VideoHost.WindowDestroyed += () =>
        {
            AppendLog("video host: destroyed");
            presenter.AttachWindow(IntPtr.Zero);
        };
        VideoHost.ClientSizeChanged += (width, height) =>
        {
            var now = Stopwatch.GetTimestamp();
            if (_lastHostSize != (width, height) &&
                Stopwatch.GetElapsedTime(_lastHostSizeTimestamp, now) > TimeSpan.FromMilliseconds(500))
            {
                _lastHostSize = (width, height);
                _lastHostSizeTimestamp = now;
                AppendLog($"video host: client {width}x{height}");
            }

            presenter.SetTargetSize(width, height);
        };
    }

    private string DescribeRenderer() => _swapChainPresenter?.DescribeRenderer ?? "d3dimage";

    private void OnVideoSessionChanged(VideoSession session)
    {
        AppendLog($"video session {session.Width}x{session.Height}");
        QueueDisplayRotationRefresh();
        if (_keymapEditing)
        {
            KeymapEditLayer.SetVideoSize((session.Width, session.Height));
        }

        if (_swapChainPresenter is null)
        {
            return;
        }

        // The swap-chain surface must be shown before the first frame is presented; otherwise the
        // presenter (correctly) skips presentation while hidden and loading would never finish.
        UpdateVideoPixelSize(session.Width, session.Height);
        LoadingPanel.Visibility = Visibility.Collapsed;
        UpdateOverlays();
        ApplyStartupFullscreen();
    }

    private void OnPresenterFramePresented()
    {
        if (_presenter is SwapChainVideoPresenter)
        {
            if (_firstFrame)
            {
                return;
            }

            PostToUi(OnFirstFramePresented);
            return;
        }

        OnFirstFramePresented();
    }

    private void OnFirstFramePresented()
    {
        UpdateVideoPixelSize(_presenter?.VideoWidth ?? 0, _presenter?.VideoHeight ?? 0);
        if (_firstFrame)
        {
            return;
        }

        _firstFrame = true;
        LoadingPanel.Visibility = Visibility.Collapsed;
        UpdateOverlays();
        RefreshKeymapOverlayVisuals();
        ApplyHudVisibility();
        ShowShortcutStrip();

        ApplyStartupFullscreen();
    }

    /// <summary>
    /// WPF overlays (loading/help/log/error) cannot be drawn above a hosted HWND. In swap-chain
    /// mode the video surface is therefore collapsed while one is open; presentation resumes when
    /// the last overlay closes.
    /// </summary>
    private void UpdateOverlays()
    {
        if (_swapChainPresenter is null)
        {
            return;
        }

        // The loading panel gates the first frame: its visibility (not _firstFrame) decides whether
        // the native surface may be shown, otherwise a hidden surface could never present frame one.
        var overlay = _helpVisible ||
                      _logVisible ||
                      LoadingPanel.Visibility == Visibility.Visible ||
                      ErrorOverlay.Visibility == Visibility.Visible;

        _swapChainPresenter.SetVisible(!overlay);
        VideoHost.Visibility = overlay ? Visibility.Collapsed : Visibility.Visible;
        if (_lastOverlayHidden != overlay)
        {
            _lastOverlayHidden = overlay;
            AppendLog($"video surface: {(overlay ? "hidden (overlay)" : "visible")}");
        }

        if (overlay && IsActive)
        {
            // Collapsing the hosted window can leave keyboard focus nowhere: the shortcuts that
            // close an overlay (F1/F2/Esc) must keep working while it is open.
            Focus();
        }
        else if (!overlay && IsActive &&
                 (Keyboard.FocusedElement is null || ReferenceEquals(Keyboard.FocusedElement, VideoHost)))
        {
            Focus();
        }

        if (!overlay)
        {
            var (width, height) = VideoHost.GetClientSize();
            if (width > 0 && height > 0)
            {
                _swapChainPresenter.SetTargetSize(width, height);
            }
        }
    }

    private void ApplyStartupFullscreen()
    {
        if (_startupFullscreenApplied)
        {
            return;
        }

        _startupFullscreenApplied = true;
        if (_effective.StartFullscreen && !_isFullscreen)
        {
            EnterFullscreen();
        }
    }

    private async Task PlayFileAsync(string file)
    {
        SetLoading("正在打开录制文件…", Path.GetFileName(file));
        _origin = Path.GetFileName(file);
        Title = "Joruvo · " + _origin;

        var source = await RecordingVideoSource.OpenAsync(file, !_options.NoPace, _cts.Token)
            .ConfigureAwait(true);
        _source = source;
        _player!.Start(source);
        SetLoading("正在等待第一帧…", "解码器已启动。");
        AppendLog($"file: {file} ({source.Codec}, {new FileInfo(file).Length / 1024} KiB)");
    }

    private void StartDeviceConnection()
    {
        _connection = new MirrorConnection(
            _presenter!,
            _options,
            _serial,
            _deviceLabel,
            _adbPath,
            _effective,
            line => PostToUi(() => AppendLog(line)));

        _connection.StatusChanged += status => PostToUi(() => OnConnectionStatus(status));
        _connection.Connected += name => PostToUi(() => OnDeviceConnected(name));
        _connection.VideoSessionChanged += session => PostToUi(() => OnVideoSessionChanged(session));
        _connection.Fatal += exception => PostToUi(() => ShowConnectionFatal(exception));
        _connection.Start();
    }

    private async void OnDeviceConnected(string name)
    {
        _origin = name;
        Title = "Joruvo · " + _origin;
        AppendLog("device: " + name);
        try
        {
            await AttachInputAsync();
        }
        catch (Exception ex)
        {
            AppendLog("输入：初始化触摸注入失败 — " + ex);
            ShowToast("键鼠控制初始化失败，请查看日志（F2）", 6);
        }
    }

    /// <summary>
    /// Reconnect/standby feedback. The first connection is already covered by the loading panel;
    /// later transitions must also keep the swap-chain surface hidden until a video session exists.
    /// </summary>
    private void OnConnectionStatus(MirrorConnectionStatus status)
    {
        var changed = !string.Equals(_lastConnectionMessage, status.Message, StringComparison.Ordinal);
        if (changed)
        {
            _lastConnectionMessage = status.Message;
            AppendLog($"connection: {status.Phase.ToString().ToLowerInvariant()} · {status.Message}");
        }
        else
        {
            // WaitingForDevice repeats the same message every second; do not rebuild overlays.
            return;
        }

        switch (status.Phase)
        {
            case MirrorConnectionPhase.Connecting:
                if (!_firstFrame)
                {
                    SetLoading("正在连接设备…", status.Message);
                }

                break;
            case MirrorConnectionPhase.Reconnecting:
                DetachInput();
                SetLoading("连接中断，正在重连…", status.Message);
                ShowToast(status.Message, 4);
                break;
            case MirrorConnectionPhase.WaitingForDevice:
                DetachInput();
                SetLoading("设备已断开", status.Message + "。保持窗口打开即可自动恢复；按 Alt+F4 关闭窗口。");
                ShowToast(status.Message, 4);
                break;
            case MirrorConnectionPhase.Streaming:
                if (_firstFrame)
                {
                    LoadingPanel.Visibility = Visibility.Collapsed;
                    UpdateOverlays();
                    ShowToast("连接已恢复", 3);
                }
                else
                {
                    SetLoading("正在等待第一帧…", "已连接设备，正在启动解码器。");
                }

                break;
        }
    }

    private void ShowConnectionFatal(Exception exception)
    {
        DetachInput();
        ShowFatal(
            exception is NoDeviceException ? "未检测到设备" : "投屏连接已中断",
            exception);
    }

    // ---- M4: input injection and device toolbar -------------------------------------------------

    /// <summary>Input injection is only possible while a session control channel is connected.</summary>
    private bool CanInjectInput =>
        _input.IsActive &&
        !_keymapEditing &&
        !_helpVisible &&
        !_logVisible &&
        ErrorOverlay.Visibility != Visibility.Visible &&
        LoadingPanel.Visibility != Visibility.Visible;

    private async Task AttachInputAsync()
    {
        if (_cts.IsCancellationRequested)
        {
            return;
        }

        if (_connection?.Control is not { } control)
        {
            // A restarted session may run without a control channel (control injection disabled in
            // the settings); an attachment left over from the previous session must not survive.
            DetachInput();
            return;
        }

        if (_input.IsActive && _input.IsAttachedTo(control))
        {
            return;
        }

        var generation = ++_inputAttachGeneration;
        var probe = MirrorSessionProbeResult.ProbeFailed(string.Empty);
        if (TouchInjectionPolicy.IsUhidRequested(_effective.TouchInjection))
        {
            AppendLog("输入：正在探测虚拟触摸屏支持…");
            var serial = _connection.ActiveSerial ?? _serial;
            try
            {
                probe = await ProbeSessionAsync(serial, _cts.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (generation != _inputAttachGeneration || _cts.IsCancellationRequested)
            {
                return;
            }

            if (_connection?.Control is not { } current || !ReferenceEquals(current, control))
            {
                return;
            }

            if (probe.RotationKnown)
            {
                // Apply before attaching so the UHID device starts with the right mapping; the mode
                // line below the attach already tells the user which path is active.
                ApplyDisplayRotation(probe.RotationDegrees, log: false);
            }
        }

        if (_input.IsActive && _input.IsAttachedTo(control))
        {
            return;
        }

        AttachInput(control, probe);
        if (_input.IsUhidInjectionActive)
        {
            if (!probe.RotationKnown)
            {
                // The combined probe could not read the rotation; retry now that the device is
                // attached, instead of waiting for the next video session change.
                QueueDisplayRotationRefresh();
            }

            // UHID_CREATE is asynchronous on the device side. Confirm once that Android actually
            // registered the device; if not, touch would otherwise do nothing for this session.
            _ = ConfirmUhidDeviceAsync(control, generation);
        }
    }

    /// <summary>Runs the combined API/device-node/rotation probe over the live adb session.</summary>
    private async Task<MirrorSessionProbeResult> ProbeSessionAsync(
        string? serial,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return MirrorSessionProbeResult.ProbeFailed("无法确定设备序列号");
        }

        try
        {
            var adb = new AdbClient(_adbPath);
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            probeCts.CancelAfter(TimeSpan.FromSeconds(6));
            var output = await adb.ShellAsync(serial, MirrorSessionProbe.Command, probeCts.Token)
                .ConfigureAwait(true);
            return MirrorSessionProbe.Parse(output);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return MirrorSessionProbeResult.ProbeFailed("探测超时（6 秒）");
        }
        catch (Exception ex)
        {
            return MirrorSessionProbeResult.ProbeFailed(ex.Message);
        }
    }

    private void AttachInput(ControlChannel control, MirrorSessionProbeResult sessionProbe)
    {
        if (_connection?.Control is not { } current || !ReferenceEquals(current, control))
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        try
        {
            _input.Attach(
                control,
                _hwndSource,
                _effective,
                sessionProbe,
                _videoPixelSize.Width,
                _videoPixelSize.Height,
                RootGrid.ActualWidth,
                RootGrid.ActualHeight,
                dpi.DpiScaleX,
                dpi.DpiScaleY);
        }
        catch (Exception ex)
        {
            AppendLog("input: attach failed — " + ex);
            ShowToast("键鼠控制初始化失败，请查看日志（F2）", 6);
            return;
        }

        // A fresh session applies the configured wake-on-connect option, so the toggle starts from
        // the display-on state whenever that option is enabled.
        if (_effective.PowerOn)
        {
            _displayOff = false;
        }

        UpdateDisplayToggle();
        UpdateDeviceDock();
        AppendLog("input: attached");
        ShowToast("键鼠控制已启用 · F1 查看快捷键 · Ctrl+Shift+T 工具栏", 4);
    }

    private async Task ConfirmUhidDeviceAsync(ControlChannel control, int attachGeneration)
    {
        try
        {
            // Give the control writer and the kernel time to register the device before asking
            // Android's input service for the device list.
            await Task.Delay(TimeSpan.FromMilliseconds(1500), _cts.Token).ConfigureAwait(true);
            if (attachGeneration != _inputAttachGeneration || _cts.IsCancellationRequested)
            {
                return;
            }

            if (_connection?.Control is not { } current || !ReferenceEquals(current, control) ||
                !_input.IsAttachedTo(control) || !_input.IsUhidInjectionActive)
            {
                return;
            }

            var serial = _connection.ActiveSerial ?? _serial;
            if (string.IsNullOrWhiteSpace(serial))
            {
                _input.FallbackToSdkInjection("无法确定设备序列号，无法确认虚拟触摸屏");
                return;
            }

            var adb = new AdbClient(_adbPath);
            using var confirmCts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            confirmCts.CancelAfter(TimeSpan.FromSeconds(6));
            var output = await adb.ShellAsync(serial, UhidDeviceProbe.Command, confirmCts.Token)
                .ConfigureAwait(true);
            if (attachGeneration != _inputAttachGeneration)
            {
                return;
            }

            if (UhidDeviceProbe.ContainsDevice(output))
            {
                AppendLog("输入：虚拟触摸屏已就绪（Joruvo Touch）");
                return;
            }

            _input.FallbackToSdkInjection("设备输入设备列表中未出现 Joruvo Touch");
        }
        catch (OperationCanceledException)
        {
            if (!_cts.IsCancellationRequested && attachGeneration == _inputAttachGeneration)
            {
                _input.FallbackToSdkInjection("确认虚拟触摸屏超时");
            }
        }
        catch (Exception ex)
        {
            if (attachGeneration == _inputAttachGeneration && !_cts.IsCancellationRequested)
            {
                _input.FallbackToSdkInjection("无法确认虚拟触摸屏：" + ex.Message);
            }
        }
    }

    private void DetachInput()
    {
        _inputAttachGeneration++;
        _rotationProbeGeneration++;

        if (!_input.IsActive)
        {
            return;
        }

        _input.Detach();
        UpdateDeviceDock();
        AppendLog("input: detached");
    }

    private void UpdateInputSurface()
    {
        if (!IsLoaded || RootGrid.ActualWidth <= 0 || RootGrid.ActualHeight <= 0)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        _input.SetSurface(RootGrid.ActualWidth, RootGrid.ActualHeight, dpi.DpiScaleX, dpi.DpiScaleY);
    }

    private void ApplyDisplayRotation(int degrees, bool log)
    {
        if (degrees is not (0 or 90 or 180 or 270) || _displayRotationDegrees == degrees)
        {
            return;
        }

        _displayRotationDegrees = degrees;
        _input.SetDisplayRotation(degrees);
        if (log)
        {
            AppendLog($"输入：显示旋转 {degrees}°（UHID 坐标映射）");
        }
    }

    /// <summary>
    /// Refreshes the rotation in the background when a new video session starts (also called after
    /// a rotation changes the encoded frame size). Only the UHID path needs it.
    /// </summary>
    private void QueueDisplayRotationRefresh()
    {
        if (_connection?.Control is not { } control ||
            _cts.IsCancellationRequested ||
            !_input.IsUhidInjectionActive ||
            !TouchInjectionPolicy.IsUhidRequested(_effective.TouchInjection))
        {
            return;
        }

        var serial = _connection.ActiveSerial ?? _serial;
        if (string.IsNullOrWhiteSpace(serial))
        {
            return;
        }

        var generation = ++_rotationProbeGeneration;
        _ = RefreshDisplayRotationAsync(control, serial, generation);
    }

    private async Task RefreshDisplayRotationAsync(
        ControlChannel control,
        string serial,
        int generation)
    {
        try
        {
            var adb = new AdbClient(_adbPath);
            var output = await adb.ShellAsync(serial, DisplayRotationProbe.Command, _cts.Token)
                .ConfigureAwait(true);
            if (generation != _rotationProbeGeneration || _cts.IsCancellationRequested)
            {
                return;
            }

            if (_connection?.Control is not { } current || !ReferenceEquals(current, control))
            {
                return;
            }

            if (DisplayRotationProbe.TryParse(output, out var degrees))
            {
                ApplyDisplayRotation(degrees, log: true);
            }
        }
        catch (OperationCanceledException)
        {
            // Window closing or session restart.
        }
        catch (Exception ex)
        {
            if (generation == _rotationProbeGeneration)
            {
                AppendLog($"输入：读取显示旋转失败，继续使用 {_displayRotationDegrees}°（{ex.Message}）");
            }
        }
    }

    /// <summary>Foreground package probe for automatic keymap switching (M5); null while disconnected.</summary>
    private async Task<string?> ReadForegroundPackageAsync(CancellationToken cancellationToken)
    {
        if (_serial is not { } serial || _connection?.Control is null)
        {
            return null;
        }

        var adb = new AdbClient(_adbPath);
        var output = await adb.ShellAsync(
            serial,
            "dumpsys window | grep -E 'mCurrentFocus|mFocusedApp'",
            cancellationToken).ConfigureAwait(false);
        return ForegroundAppParser.ParsePackage(output);
    }

    private void OnKeymapNotice(string message)
    {
        AppendLog("keymap: " + message);
        if (_keymapEditing)
        {
            // The in-place session edits one file; an external profile change must not replace it.
            KeymapEditLayer.Notify("键位状态：" + message);
            return;
        }

        RefreshKeymapOverlay(force: true);
        ShowToast(message, 3);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        if (_controlBarVisible)
        {
            PositionControlBar();
        }
    }

    private void OnWindowLocationChanged(object? sender, EventArgs e)
    {
        if (!_keymapEditing || !_keymapEditWindow.IsVisible)
        {
            return;
        }

        // The editor window is a separate top-level HWND and does not follow the mirror window.
        UpdateKeymapEditorLayout();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_keymapEditing)
        {
            // The editor window and the mirror window are separate HWNDs; depending on which one
            // owns keyboard focus, the recording key may arrive here instead of the UserControl.
            if (KeymapEditLayer.TryCaptureKey(e))
            {
                return;
            }

            // Exit/save shortcuts keep working even when the mirror window owns the keyboard.
            if (HandleKeymapEditShortcut(e))
            {
                return;
            }

            // Defensive fallback for hosts that embed the editor in this window (the old Popup
            // host): keys typed into an inspector field must not be marked handled here, or WPF
            // suppresses the matching text input (digits, Delete, caret keys).
            if (KeymapEditLayer.IsEditingTextField)
            {
                return;
            }

            HandleKeymapEditKey(e);
            return;
        }

        if (!CanInjectInput)
        {
            return;
        }

        var key = KeyEventHelper.EffectiveKey(e);
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (IsLocalShortcut(key, control, shift))
        {
            if (control && shift && key == Key.V)
            {
                OpenSendTextDialog();
                e.Handled = true;
            }
            else if (control && shift && key == Key.T)
            {
                ToggleControlBar();
                e.Handled = true;
            }
            else if (control && shift && key == Key.E)
            {
                ToggleKeymapEditMode();
                e.Handled = true;
            }

            return;
        }

        // Ctrl+V pastes the host clipboard on the device: setting the clipboard first is more
        // reliable than injecting a key that races against the clipboard update.
        if (control && !shift && key == Key.V)
        {
            if (_input.SendHostClipboard(paste: true))
            {
                ShowToast("已把本机剪贴板粘贴到设备", 2);
                e.Handled = true;
            }

            return;
        }

        if (!_input.CapturesKeyboard)
        {
            return;
        }

        // Raw Input already delivered this physical key; injecting it again here would double
        // every trigger, and an IME-freed key would be lost if we waited for this path.
        if (_input.RawKeyboardActive)
        {
            e.Handled = true;
            return;
        }

        // The keymap owns the keyboard while it is enabled. An unmapped key must not fall through
        // to the window's local shortcuts (Alt+H is the only remaining HUD shortcut).
        _input.KeyDown(key);
        e.Handled = true;
    }

    /// <summary>
    /// Edit-mode shortcuts that must also work while an inspector text field owns the keyboard.
    /// Returns true when the key was consumed (or deliberately left to the system).
    /// </summary>
    private bool HandleKeymapEditShortcut(KeyEventArgs e)
    {
        var key = KeyEventHelper.EffectiveKey(e);
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (key == Key.F4 && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            // Keep the system close gesture working; OnClosing asks to save first.
            return true;
        }

        switch (key)
        {
            case Key.Escape:
                TryExitKeymapEditMode();
                e.Handled = true;
                return true;
            case Key.S when control:
                KeymapEditLayer.Save(saveAs: shift);
                e.Handled = true;
                return true;
            case Key.E when control && shift:
                TryExitKeymapEditMode();
                e.Handled = true;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Editing keys used while the canvas (not a text field) owns the keyboard.</summary>
    private void HandleKeymapEditKey(KeyEventArgs e)
    {
        var key = KeyEventHelper.EffectiveKey(e);
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        switch (key)
        {
            case Key.Delete:
                KeymapEditLayer.DeleteSelected();
                break;
            case Key.Left:
                KeymapEditLayer.NudgeSelected(shift ? -10 : -1, 0);
                break;
            case Key.Right:
                KeymapEditLayer.NudgeSelected(shift ? 10 : 1, 0);
                break;
            case Key.Up:
                KeymapEditLayer.NudgeSelected(0, shift ? -10 : -1);
                break;
            case Key.Down:
                KeymapEditLayer.NudgeSelected(0, shift ? 10 : 1);
                break;
        }

        // Swallow every editing key so H/M/S/F1/F2/F3 etc. never reach the device or the mirror
        // window's global shortcuts while the frozen edit layer is open.
        e.Handled = true;
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (_keymapEditing)
        {
            // Fields in the editor own their key lifecycle; only swallow the canvas' key-ups.
            if (!KeymapEditLayer.IsEditingTextField)
            {
                e.Handled = true;
            }

            return;
        }

        if (!CanInjectInput)
        {
            return;
        }

        var key = KeyEventHelper.EffectiveKey(e);
        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        // Keys whose DOWN was intercepted locally must not produce an orphan UP.
        if (IsLocalShortcut(key, control, shift) || (control && !shift && key == Key.V))
        {
            return;
        }

        if (!_input.CapturesKeyboard)
        {
            return;
        }

        // See OnPreviewKeyDown: raw keyboard owns keymap triggers while it is registered.
        if (_input.RawKeyboardActive)
        {
            e.Handled = true;
            return;
        }

        _input.KeyUp(key);
        e.Handled = true;
    }

    /// <summary>
    /// Local keys handled by the window rather than injected into the keymap. Raw Input is
    /// system-wide, so it also has to skip Esc/F1–F3/F11, Alt+H, clipboard paste and the other
    /// shortcuts that WPF still consumes from the normal key path.
    /// </summary>
    private bool IsRawKeyboardLocalShortcut(Key key)
    {
        // Raw reports are authoritative, but a modifier that was already held when the raw device
        // was registered may only be visible to WPF. Union both states for local-shortcut routing.
        var modifiers = _input.RawModifiers | Keyboard.Modifiers;
        var control = (modifiers & ModifierKeys.Control) != 0;
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        return IsLocalShortcut(key, control, shift, modifiers) ||
               (control && !shift && key == Key.V);
    }

    private bool IsLocalShortcut(Key key, bool control, bool shift, ModifierKeys? modifiers = null)
    {
        if (key is Key.Escape or Key.F1 or Key.F2 or Key.F3 or Key.F11)
        {
            return true;
        }

        var alt = ((modifiers ?? Keyboard.Modifiers) & ModifierKeys.Alt) != 0;
        if (key == Key.F4 && alt)
        {
            // Alt+F4 is the documented way to close the mirror window. Leave it to the system even
            // while the keymap layer (or Raw Input) would otherwise consume the keyboard.
            return true;
        }

        if (control && shift && (key == Key.V || key == Key.T || key == Key.E))
        {
            return true;
        }

        if (alt && (key == Key.H ||
                    key == Key.OemOpenBrackets || key == Key.OemCloseBrackets))
        {
            return true;
        }

        // Volume is the only remaining single-key local shortcut; HUD/mute/snapshot are gone.
        return !_input.CapturesKeyboard &&
               (key == Key.OemOpenBrackets || key == Key.OemCloseBrackets);
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsControlBarEvent(e.OriginalSource))
        {
            // The Popup content is logically parented to this window, so its clicks tunnel here
            // first. They belong to the toolbar, not to the device.
            return;
        }

        if (_keymapEditing)
        {
            if (KeymapEditLayer.TryCaptureMouse(e))
            {
                e.Handled = true;
            }

            return;
        }

        if (!CanInjectInput)
        {
            return;
        }

        var button = ToPointerButton(e.ChangedButton);
        if (button is null)
        {
            return;
        }

        if (_input.MouseDown(button.Value, e.GetPosition(this)))
        {
            e.Handled = true;
        }
    }

    private void OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (IsControlBarEvent(e.OriginalSource))
        {
            return;
        }

        if (_keymapEditing)
        {
            return;
        }

        if (!_input.IsActive)
        {
            return;
        }

        var point = e.GetPosition(this);
        _input.MouseMove(point);

        // Fullscreen mode: moving the pointer to the very top edge reveals the toolbar.
        if (_isFullscreen && !_controlBarVisible && point.Y <= 4 && CanInjectInput)
        {
            ShowControlBar();
        }
    }

    private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (IsControlBarEvent(e.OriginalSource))
        {
            return;
        }

        if (_keymapEditing)
        {
            return;
        }

        if (!_input.IsActive)
        {
            return;
        }

        var button = ToPointerButton(e.ChangedButton);
        if (button is null)
        {
            return;
        }

        if (_input.MouseUp(button.Value, e.GetPosition(this)))
        {
            e.Handled = true;
        }
    }

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (IsControlBarEvent(e.OriginalSource))
        {
            return;
        }

        if (_keymapEditing || !CanInjectInput)
        {
            return;
        }

        if (_input.Wheel(e.Delta, e.GetPosition(this)))
        {
            e.Handled = true;
        }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        // Give the next window (send-text dialog, keymap editor, another app) its own input
        // language back. The mirror window is an input surface and must not compose text.
        EnglishInputLock.Restore();
        _input.ReleaseAll();

        // The in-place editor lives in a topmost owned window; hide it with the mirror so it does
        // not keep floating over other applications when the mirror loses focus or is minimized.
        if (_keymapEditing)
        {
            var foreground = WindowFocus.ForegroundWindow;
            var main = _hwndSource?.Handle ?? IntPtr.Zero;
            var editor = _keymapEditWindow.Handle;
            // Activating the editor window makes it the foreground window; that is the editor
            // working, not the mirror losing focus. Only hide for another application.
            if (foreground != IntPtr.Zero &&
                foreground != main &&
                foreground != editor &&
                WindowFocus.ForegroundProcessId != Environment.ProcessId)
            {
                HideKeymapEditor();
            }
        }

        // Clicking the toolbar (a separate HWND) may look like deactivation; only hide when the
        // window really lost focus.
        if (_controlBarVisible)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(300),
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                if (!IsActive)
                {
                    HideControlBar();
                }
            };
            timer.Start();
        }
    }

    private void OnInputLookStateChanged(bool active)
    {
        if (!active)
        {
            return;
        }

        // Entering the profile's FPS look is a good moment to name the way out. The profile decides
        // whether the trigger toggles FPS or ends it on release; the mirror itself no longer owns a
        // look source, so a right-button hint would be wrong.
        if (!_isFullscreen || !_input.IsFpsMode)
        {
            return;
        }

        _hudNotice = _input.IsFpsHold
            ? "FPS 视角：松开触发键退出"
            : "FPS 视角：再按一次触发键退出";
        _hudNoticeTimestamp = Stopwatch.GetTimestamp();
    }

    private static PointerButton? ToPointerButton(MouseButton button)
    {
        return button switch
        {
            MouseButton.Left => PointerButton.Left,
            MouseButton.Right => PointerButton.Right,
            MouseButton.Middle => PointerButton.Middle,
            MouseButton.XButton1 => PointerButton.X1,
            MouseButton.XButton2 => PointerButton.X2,
            _ => null,
        };
    }

    private void UpdateDeviceDock(bool preserveVideoSize = false)
    {
        HideControlBar();
        MorePopup.IsOpen = false;
        var previous = DockWidth;
        DeviceDock.Visibility = !_isFullscreen && _input.IsActive && _settings.ShowDeviceBar
            ? Visibility.Visible : Visibility.Collapsed;
        LayoutDeviceButtons();
        if (_isFullscreen || previous == DockWidth)
        {
            return;
        }

        if (preserveVideoSize && !_fitToWorkArea && RootGrid.ActualHeight > 0)
        {
            var frame = WindowGeometry.GetFrame(this);
            var available = WindowGeometry.GetWorkArea(this).Width - frame.Width - DockWidth;
            var scale = Math.Min(1, Math.Max(1, available) / Math.Max(1, RootGrid.ActualWidth));
            WindowGeometry.SetClientSize(this, RootGrid.ActualWidth * scale + DockWidth,
                RootGrid.ActualHeight * scale);
            return;
        }

        if (preserveVideoSize && _fitToWorkArea && !_preFitBounds.IsEmpty)
        {
            _preFitBounds.Width = Math.Max(MinWidth, _preFitBounds.Width + DockWidth - previous);
        }

        ScheduleWindowFit();
    }

    private void LayoutDeviceButtons()
    {
        // Move the same controls between hosts so display state and accessibility stay in sync.
        var docked = DockWidth > 0;
        var count = docked ? DockItemCount(_deviceItems, DeviceDock.ActualHeight) : 0;
        if (docked ? DockButtons.Children.Count == count && ControlBarRail.Children.Count == 0
                   : ControlBarRail.Children.Count == _deviceItems.Length)
        {
            return;
        }

        MorePopup.IsOpen = false;
        ControlBarRail.Children.Clear();
        DockButtons.Children.Clear();
        MoreButtons.Children.Clear();
        for (var i = 0; i < _deviceItems.Length; i++)
        {
            var item = _deviceItems[i];
            if (item is Border)
            {
                item.Width = docked ? 22 : 1;
                item.Height = docked ? 1 : 22;
                item.Margin = docked ? new Thickness(0, 6, 0, 6) : new Thickness(6, 0, 6, 0);
            }
            else
            {
                item.Margin = docked ? new Thickness(0) : new Thickness(2, 0, 2, 0);
            }

            if (!docked)
            {
                ControlBarRail.Children.Add(item);
            }
            else if (i < count)
            {
                DockButtons.Children.Add(item);
            }
            else if (item is Button)
            {
                MoreButtons.Children.Add(item);
            }
        }

        MoreButton.Visibility = MoreButtons.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static int DockItemCount(FrameworkElement[] items, double height)
    {
        var used = 0;
        var count = 0;
        for (var i = 0; i < items.Length; i++)
        {
            used += items[i] is Border ? 13 : 40;
            if (used > height)
            {
                return count;
            }

            if (items[i] is Button && used + 40 <= height)
            {
                count = i + 1;
            }
        }

        return items.Length;
    }

    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (CanInjectInput)
        {
            MorePopup.IsOpen = true;
        }
    }

    private void ToggleControlBar()
    {
        if (!_isFullscreen)
        {
            _settings.ShowDeviceBar = !_settings.ShowDeviceBar;
            UpdateDeviceDock(preserveVideoSize: true);
            if (!_settings.Save())
            {
                ShowToast("工具栏偏好保存失败，请检查设置目录写入权限", 4);
            }

            return;
        }

        if (_controlBarVisible)
        {
            HideControlBar();
        }
        else
        {
            ShowControlBar();
        }
    }

    private void ShowControlBar()
    {
        if (!_isFullscreen || !_input.IsActive || _controlBarVisible || RootGrid.ActualWidth <= 0)
        {
            return;
        }

        ControlBar.IsOpen = true;
        _controlBarVisible = true;
        PositionControlBar();
        StartControlBarHideTimer(3.5);
    }

    /// <summary>
    /// Sizes the icon rail for the current window width and centers the Popup on the video.
    /// The rail wraps into a second row in a narrow window instead of running off the screen.
    /// </summary>
    private void PositionControlBar()
    {
        if (RootGrid.ActualWidth <= 0)
        {
            return;
        }

        ControlBarRail.MaxWidth = Math.Max(200, RootGrid.ActualWidth - 24);
        ControlBarCard.UpdateLayout();
        var width = ControlBarCard.ActualWidth;
        ControlBar.HorizontalOffset = Math.Max(8, (RootGrid.ActualWidth - width) / 2);
        ControlBar.VerticalOffset = 10;
    }

    private void HideControlBar()
    {
        _controlBarHideTimer?.Stop();
        if (!_controlBarVisible && !ControlBar.IsOpen)
        {
            return;
        }

        ControlBar.IsOpen = false;
        _controlBarVisible = false;
    }

    /// <summary>
    /// True when a preview mouse event came from the dock or a toolbar popup. Its content is logically
    /// parented to the window, so those events would otherwise be injected into the device before
    /// the button can handle them.
    /// </summary>
    private bool IsControlBarEvent(object? source) =>
        ControlBarEventFilter.IsWithin(ControlBarCard, source) ||
        ControlBarEventFilter.IsWithin(DeviceDock, source) ||
        ControlBarEventFilter.IsWithin(MoreCard, source);

    private void StartControlBarHideTimer(double seconds)
    {
        if (_controlBarHideTimer is null)
        {
            _controlBarHideTimer = new DispatcherTimer(DispatcherPriority.Background);
            _controlBarHideTimer.Tick += (_, _) =>
            {
                _controlBarHideTimer!.Stop();
                if (!ControlBarCard.IsMouseOver && !ControlBarCard.IsKeyboardFocusWithin)
                {
                    HideControlBar();
                }
            };
        }

        _controlBarHideTimer.Interval = TimeSpan.FromSeconds(seconds);
        _controlBarHideTimer.Stop();
        _controlBarHideTimer.Start();
    }

    private void OnControlBarMouseEnter(object sender, MouseEventArgs e)
    {
        _controlBarHideTimer?.Stop();
    }

    private void OnControlBarMouseLeave(object sender, MouseEventArgs e)
    {
        if (_controlBarVisible)
        {
            StartControlBarHideTimer(1.2);
        }
    }

    private void OnControlBarClick(object sender, RoutedEventArgs e)
    {
        MorePopup.IsOpen = false;
        if (!CanInjectInput || sender is not Button { Tag: string action })
        {
            return;
        }

        switch (action)
        {
            case "Back":
                _input.Back();
                // BACK_OR_SCREEN_ON wakes the panel first, so a back press also clears the toggle.
                if (_displayOff)
                {
                    _displayOff = false;
                    UpdateDisplayToggle();
                }

                break;
            case "Home":
                _input.Tap(AndroidKeyCode.Home);
                break;
            case "Recents":
                _input.Tap(AndroidKeyCode.AppSwitch);
                break;
            case "VolumeUp":
                _input.Tap(AndroidKeyCode.VolumeUp);
                break;
            case "VolumeDown":
                _input.Tap(AndroidKeyCode.VolumeDown);
                break;
            case "Power":
                _input.Tap(AndroidKeyCode.Power);
                // The power key toggles the panel, so the single display button follows it.
                _displayOff = !_displayOff;
                UpdateDisplayToggle();
                break;
            case "DisplayToggle":
                ToggleDeviceDisplay();
                break;
            case "Rotate":
                _input.Command(ControlMessageType.RotateDevice);
                break;
            case "Notifications":
                _input.Command(ControlMessageType.ExpandNotificationPanel);
                break;
            case "SettingsPanel":
                _input.Command(ControlMessageType.ExpandSettingsPanel);
                break;
        }
    }

    /// <summary>
    /// Turns the device display off and back on through one button. The device does not report
    /// display power, so the button follows the state this session last requested.
    /// </summary>
    private void ToggleDeviceDisplay()
    {
        if (!_input.IsActive)
        {
            ShowToast("控制通道未启用，无法切换设备屏幕", 3);
            return;
        }

        _displayOff = !_displayOff;
        _input.SetDisplayPower(!_displayOff);
        UpdateDisplayToggle();
        ShowToast(_displayOff ? "已关闭设备屏幕（投屏继续）" : "已点亮设备屏幕", _displayOff ? 3 : 2);
    }

    private void UpdateDisplayToggle()
    {
        DisplayToggleIcon.Data = Geometry.Parse(_displayOff ? DisplayOffIconData : DisplayOnIconData);
        DisplayToggleButton.ToolTip = _displayOff
            ? "亮屏：点亮设备屏幕"
            : "息屏：关闭设备屏幕（投屏继续）";
        AutomationProperties.SetName(DisplayToggleButton, _displayOff ? "亮屏" : "息屏");
    }

    private void OpenSendTextDialog()
    {
        if (!_input.IsActive)
        {
            ShowToast("控制通道未启用，无法发送文本", 3);
            return;
        }

        // The send-text dialog needs the user's real IME (Chinese/Japanese/Korean); do not let the
        // mirror window's English lock leak into it. The flag also blocks a delayed layout-change
        // handler from locking English again while the modal dialog is open.
        _textInputDialogOpen = true;
        EnglishInputLock.Restore();
        try
        {
            var dialog = new TextInputWindow { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                return;
            }

            if (_input.SendText(dialog.TextValue, dialog.PasteAfterSend))
            {
                ShowToast("文本已发送到设备", 3);
                AppendLog($"input: sent {dialog.TextValue.Length} chars to device clipboard");
            }
            else
            {
                ShowToast("文本发送失败：控制通道已断开", 3);
            }
        }
        finally
        {
            _textInputDialogOpen = false;
            EnsureMirrorInputLanguage();
        }
    }

    private void UpdateVideoPixelSize(int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        if (_videoPixelSize.Width == width && _videoPixelSize.Height == height)
        {
            return;
        }

        var landscape = width >= height;
        if (_lastLandscape is not null && _lastLandscape != landscape)
        {
            ShowToast(landscape ? "已切换为横屏，窗口已适配" : "已切换为竖屏，窗口已适配");
        }

        _lastLandscape = landscape;
        _videoPixelSize = (width, height);
        _videoAspect = (double)width / height;
        _lastHudTimestamp = 0;
        _hudDecodeFps = 0;
        _hudPresentFps = 0;
        _input.SetVideoSize(width, height);
        ScheduleWindowFit();
    }

    private void ScheduleWindowFit()
    {
        if (_fitPending || _videoAspect <= 0)
        {
            return;
        }

        _fitPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _fitPending = false;
            FitWindowToVideo(fitWorkArea: _fitToWorkArea);
        }));
    }

    /// <summary>
    /// Sizes the client area to the video aspect so the picture fills the window (no letterboxing).
    /// At normal size one video pixel maps to one physical screen pixel; the window is capped to
    /// the monitor work area and re-centered. <paramref name="fitWorkArea"/> is used by the
    /// maximize gesture and scales up to the largest aspect-preserving area.
    /// </summary>
    private void FitWindowToVideo(bool fitWorkArea)
    {
        if (_isFullscreen)
        {
            // Fullscreen owns the monitor rectangle; the swap chain letterboxes the video instead.
            _fitAfterRestore = true;
            return;
        }

        if (_videoAspect <= 0 || _videoPixelSize.Width <= 0 || _videoPixelSize.Height <= 0)
        {
            return;
        }

        if (!IsLoaded || PresentationSource.FromVisual(this) is null ||
            WindowState == WindowState.Minimized)
        {
            _fitAfterRestore = true;
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var work = WindowGeometry.GetWorkArea(this);
        var frame = WindowGeometry.GetFrame(this);
        const double margin = 16;
        var maxWidth = Math.Max(120, work.Width - frame.Width - DockWidth - margin * 2);
        var maxHeight = Math.Max(80, work.Height - frame.Height - margin * 2);

        var viewport = VideoViewport.FitToBox(
            _videoPixelSize.Width,
            _videoPixelSize.Height,
            dpi.DpiScaleX,
            dpi.DpiScaleY,
            maxWidth,
            maxHeight,
            allowUpscale: fitWorkArea);

        _applyingWindowGeometry = true;
        try
        {
            WindowGeometry.SetClientSize(this, viewport.Width + DockWidth, viewport.Height);
            _fitToWorkArea = fitWorkArea;
            _fitAfterRestore = false;
        }
        finally
        {
            _applyingWindowGeometry = false;
        }

        AppendLog(
            $"window: client {viewport.Width:0}x{viewport.Height:0} DIP for " +
            $"{_videoPixelSize.Width}x{_videoPixelSize.Height} video " +
            $"(work {work.Width:0}x{work.Height:0}, frame {frame.Width:0}x{frame.Height:0})");
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized)
        {
            // A topmost editor window would otherwise keep floating over the desktop.
            HideKeymapEditor();
        }

        if (_handlingStateChange || _isFullscreen)
        {
            return;
        }

        if (WindowState == WindowState.Maximized)
        {
            // There is no aspect-preserving native maximize; turn it into "fit to work area"
            // (and toggle back to the previous bounds on the next maximize gesture).
            _handlingStateChange = true;
            try
            {
                var restore = RestoreBounds;
                WindowState = WindowState.Normal;
                if (_fitToWorkArea)
                {
                    RestoreBoundsCore(_preFitBounds);
                    _fitToWorkArea = false;
                    _fitAfterRestore = false;
                }
                else if (_videoAspect > 0)
                {
                    _preFitBounds = restore;
                    FitWindowToVideo(fitWorkArea: true);
                }
            }
            finally
            {
                _handlingStateChange = false;
            }

            return;
        }

        if (WindowState == WindowState.Normal && _fitAfterRestore)
        {
            ScheduleWindowFit();
        }
    }

    private void RestoreBoundsCore(Rect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        _applyingWindowGeometry = true;
        try
        {
            Width = bounds.Width;
            Height = bounds.Height;
            Left = bounds.Left;
            Top = bounds.Top;
        }
        finally
        {
            _applyingWindowGeometry = false;
        }
    }

    /// <summary>
    /// Fallback for legacy IMM32 IMEs: Windows replaces the virtual key with VK_PROCESSKEY before
    /// the window procedure runs. At this point (before TranslateMessage) ImmGetVirtualKey still
    /// returns the real key, so inject it into the keymap directly and stop the message from
    /// reaching the IME. Only messages for the mirror/video HWND are touched, so typing Chinese in
    /// TextInputWindow or the editor's name/comment boxes keeps its normal IME behavior.
    /// </summary>
    private void OnThreadPreprocessMessage(ref MSG msg, ref bool handled)
    {
        if (handled || _keymapEditing || !_input.CapturesKeyboard || _hwndSource is null)
        {
            return;
        }

        // Raw Input already reported the physical key; recovering VK_PROCESSKEY here would inject
        // the same trigger a second time.
        if (_input.RawKeyboardActive)
        {
            return;
        }

        if (msg.message is not (WmKeyDown or WmSysKeyDown or WmKeyUp or WmSysKeyUp) ||
            msg.wParam.ToInt64() != ImeInterop.VkProcessKey)
        {
            return;
        }

        if (msg.hwnd != _hwndSource.Handle && msg.hwnd != VideoHost.WindowHandle)
        {
            return;
        }

        var virtualKey = ImeInterop.ResolveProcessKey(msg.hwnd, msg.lParam.ToInt64());
        if (virtualKey is 0 or ImeInterop.VkProcessKey)
        {
            return;
        }

        var key = KeyInterop.KeyFromVirtualKey(virtualKey);
        if (key is Key.None or Key.ImeProcessed)
        {
            return;
        }

        if (msg.message is WmKeyDown or WmSysKeyDown)
        {
            _input.KeyDown(key);
        }
        else
        {
            _input.KeyUp(key);
        }

        // Skip TranslateMessage/DispatchMessage entirely: the IME must not see this key again.
        handled = true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // The mirror is an input surface, not an editor. If a TSF IME still sends composition
        // messages despite the detached context, swallow them so no candidate window appears over
        // the mirror; Raw Input already delivered the physical keys to the keymap.
        if (!_keymapEditing && _input.CapturesKeyboard &&
            msg is WmImeStartComposition or WmImeEndComposition or WmImeComposition or
                WmImeSetContext or WmImeNotify or WmImeChar or WmImeRequest)
        {
            handled = true;
            return IntPtr.Zero;
        }

        if (msg is WmSetFocus or WmInputLangChange)
        {
            if (msg == WmInputLangChange)
            {
                // An IME/layout switch can strand a WPF-path key (its UP may arrive with a different
                // key mapping). Raw Input reports the physical UP independently, so the common
                // Alt+Shift layout switch must not drop a held FPS view / keymap action. Direct
                // input keeps the old safety release.
                if (_input.RawKeyboardActive && _input.IsKeymapActive)
                {
                    AppendLog("input: keyboard layout changed; raw keymap state kept");
                }
                else
                {
                    _input.ReleaseAll();
                }
            }

            // Focus changes and keyboard-layout switches can give the HWND a new IME context.
            // Re-apply the detach; the mirror window never hosts editable text. Also put a manual
            // Alt+Shift back on the locked English layout without blocking the message handler.
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    ImeInterop.DisableForWindow(hwnd);
                    EnsureMirrorInputLanguage();
                }),
                DispatcherPriority.Input);
        }

        if (msg == WmClipboardUpdate)
        {
            _input.OnHostClipboardChanged();
            return IntPtr.Zero;
        }

        if (msg == WindowGeometry.WmSizing &&
            _videoAspect > 0 &&
            !_isFullscreen &&
            !_applyingWindowGeometry &&
            !_handlingStateChange)
        {
            _fitToWorkArea = false;
            if (WindowGeometry.ConstrainAspect(hwnd, wParam.ToInt32(), lParam, _videoAspect,
                    (int)Math.Round(DockWidth * VisualTreeHelper.GetDpi(this).DpiScaleX)))
            {
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_videoAspect > 0 && !_isFullscreen)
        {
            ScheduleWindowFit();
        }
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);

        // WPF/Windows can associate a fresh IME context when the window is activated or the input
        // language changes; re-detach so mapped keys never go back to IME composition.
        if (_hwndSource is { } source)
        {
            ImeInterop.DisableForWindow(source.Handle);
        }

        EnsureMirrorInputLanguage();

        // Restore the editor window after alt-tab/minimize or a modal dialog closed.
        if (_keymapEditing && _keymapEditorDialogDepth == 0 &&
            (!_keymapEditWindow.IsVisible || !KeymapEditLayer.IsKeyboardFocusWithin))
        {
            ShowKeymapEditor(focus: true);
        }

        if (Keyboard.FocusedElement is null || ReferenceEquals(Keyboard.FocusedElement, VideoHost))
        {
            // HwndHost participates in the focus scope; keep keyboard shortcuts on the window.
            Focus();
        }
    }

    /// <summary>
    /// Keeps the mirror window on an English keyboard layout so a background Chinese/Japanese/Korean
    /// IME cannot draw its status or candidate window over the video. Owned text dialogs and the
    /// keymap editor are separate windows and get the original layout back.
    /// </summary>
    private void EnsureMirrorInputLanguage()
    {
        if (!IsActive || _keymapEditing || _textInputDialogOpen)
        {
            return;
        }

        EnglishInputLock.Ensure(AppendLog);
    }

    protected override void OnClosed(EventArgs e)
    {
        EnglishInputLock.Restore();
        _toastTimer?.Stop();
        _controlBarHideTimer?.Stop();
        ComponentDispatcher.ThreadPreprocessMessage -= OnThreadPreprocessMessage;
        if (_hwndSource is not null)
        {
            if (_clipboardListenerRegistered)
            {
                RemoveClipboardFormatListener(_hwndSource.Handle);
                _clipboardListenerRegistered = false;
            }

            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        _input.Dispose();
        base.OnClosed(e);
    }
    private void SetLoading(string title, string detail)
    {
        LoadingPanel.Visibility = Visibility.Visible;
        LoadingTitle.Text = title;
        LoadingDetail.Text = detail;
        UpdateOverlays();
    }

    private void ShowFatal(string fallbackTitle, Exception exception, string? extraHint = null)
    {
        if (_keymapEditing)
        {
            // Reconnection failures must not leave the frozen edit layer on top of the error card.
            ExitKeymapEditMode(showToast: false);
        }

        var title = fallbackTitle;
        var detail = exception.Message;
        var hint = extraHint ?? "可以返回设备管理器检查连接，再重新投屏。";
        ErrorDependencyButton.Visibility = Visibility.Collapsed;

        switch (exception)
        {
            case NoDeviceException:
                title = "未检测到设备";
                hint = "连接手机并开启 USB 调试，或从设备管理器使用无线调试。";
                break;
            case FileNotFoundException missing when IsMissingDependency(missing):
                title = "缺少运行依赖";
                hint = "点击“下载依赖”自动下载 FFmpeg / scrcpy-server（不会安装到系统），完成后请重新投屏。";
                ErrorDependencyButton.Visibility = Visibility.Visible;
                break;
            case AdbException:
                var info = AdbErrorInfo.Describe(exception);
                title = info.Title;
                detail = info.Detail;
                hint = info.AdbMissing
                    ? "点击“依赖…”自动下载 adb，或在设备管理器中选择现有的 adb.exe。"
                    : "请按提示检查手机与数据线，然后返回设备管理器重试。";
                break;
        }

        LoadingPanel.Visibility = Visibility.Collapsed;
        HudLayer.Visibility = Visibility.Collapsed;
        ErrorOverlay.Visibility = Visibility.Visible;
        _input.ReleaseAll();
        ErrorTitle.Text = title;
        ErrorDetail.Text = detail;
        ErrorHint.Text = _options.File is not null
            ? "录制文件可能不完整或不是 .joruvo。可查看日志，或换一个录制文件。"
            : hint;
        ErrorPrimaryButton.Content = _options.File is not null ? "关闭" : "返回设备管理器";
        UpdateOverlays();

        AppendLog("ERROR: " + title + " — " + exception.Message);
        AppendLog(exception.ToString());
    }

    private void UpdateStatus()
    {
        var maybeStats = _player?.Statistics.Snapshot() ?? _connection?.VideoStatistics?.Snapshot();
        if (maybeStats is not VideoStatsSnapshot stats)
        {
            return;
        }

        var (fps, presentFps) = UpdateHudFps(stats);
        var hud = BuildHudPresentation(stats, fps, presentFps);

        LogIntervalStats(stats);

        if (_swapChainPresenter is not null)
        {
            UpdateSwapChainHud(hud);
        }
        else
        {
            UpdateWpfHud(hud);
        }

        if (!_firstFrame && stats.PresentedFrames > 0)
        {
            _firstFrame = true;
            LoadingPanel.Visibility = Visibility.Collapsed;
            UpdateOverlays();
            RefreshKeymapOverlayVisuals();
            ApplyHudVisibility();
        }
    }

    /// <summary>
    /// Rough perceived A/V skew: the audio packet arrives later than the video packet for the same
    /// device PTS, and the audio buffer/output adds more delay. Negative means audio leads.
    /// </summary>
    private double EstimateAvOffset(AudioStatsSnapshot audio)
    {
        var videoOffset = _connection?.VideoArrivalOffsetMs ?? double.NaN;
        if (!double.IsFinite(audio.ArrivalOffsetMs) || !double.IsFinite(videoOffset))
        {
            return double.NaN;
        }

        return audio.ArrivalOffsetMs - videoOffset + audio.BufferMs;
    }

    /// <summary>
    /// Builds the four mirror-HUD metrics. Detailed audio/control/raw-input counters stay in the
    /// five-second F2 log line so the overlay stays glanceable while playing.
    /// </summary>
    private HudPresentation BuildHudPresentation(
        VideoStatsSnapshot stats,
        double decodeFps,
        double presentFps)
    {
        var shownFps = presentFps > 0 ? presentFps : decodeFps;
        var targetFps = _effective.MaxFps;
        var fpsTone = targetFps > 0 && shownFps < targetFps * 0.7
            ? HudMetricTone.Warning
            : HudMetricTone.Live;
        var decodeTone = stats.AverageDecodeMs switch
        {
            >= 20 => HudMetricTone.Danger,
            >= 8 => HudMetricTone.Warning,
            _ => HudMetricTone.Live,
        };

        var metrics = new[]
        {
            new HudMetric("FPS", $"{shownFps:0.0}", fpsTone),
            new HudMetric("RES", $"{stats.Width}×{stats.Height}"),
            new HudMetric("LINK", $"{stats.BitrateMbps:0.0} Mbps", HudMetricTone.Accent),
            new HudMetric("DECODE", $"{stats.AverageDecodeMs:0.00} ms", decodeTone),
        };

        var mode = _input.KeymapStatusText;
        if (!string.IsNullOrWhiteSpace(mode))
        {
            mode = mode.Trim();
            if (mode.StartsWith("键位：", StringComparison.Ordinal))
            {
                mode = mode["键位：".Length..].Trim();
            }
        }

        var origin = string.IsNullOrWhiteSpace(_origin) ? "投屏" : _origin;
        return new HudPresentation(origin, mode, metrics);
    }

    /// <summary>Updates the WPF HUD used by the D3DImage renderer.</summary>
    private void UpdateWpfHud(HudPresentation hud)
    {
        if (HudFpsText is null || hud.Metrics.Count < 4)
        {
            return;
        }

        HudOriginText.Text = hud.Origin;
        SetHudMetric(HudFpsText, hud.Metrics[0]);
        SetHudMetric(HudResText, hud.Metrics[1]);
        SetHudMetric(HudBitrateText, hud.Metrics[2]);
        SetHudMetric(HudLatencyText, hud.Metrics[3]);

        if (string.IsNullOrWhiteSpace(hud.Mode))
        {
            HudModeText.Text = string.Empty;
            HudModeBadge.Visibility = Visibility.Collapsed;
        }
        else
        {
            HudModeText.Text = hud.Mode;
            HudModeBadge.Visibility = Visibility.Visible;
        }

        UpdateHudLayout();
    }

    /// <summary>Brush for a HUD metric tone; the status dot stays green (it means "live", not "healthy").</summary>
    private Brush HudToneBrush(HudMetricTone tone) => (Brush)FindResource(tone switch
    {
        HudMetricTone.Accent => "AccentBrush",
        HudMetricTone.Live => "LiveBrush",
        HudMetricTone.Warning => "WarningBrush",
        HudMetricTone.Danger => "DangerBrush",
        _ => "TextBrush",
    });

    private void SetHudMetric(TextBlock target, HudMetric metric)
    {
        target.Text = metric.Value;
        target.Foreground = HudToneBrush(metric.Tone);
    }

    /// <summary>
    /// Places the WPF HUD with the same rules as the Direct2D one: the status line and the chip row
    /// move into the letterbox bars whenever the window shows them, and shed optional cells before
    /// they are allowed to grow over the picture. Falls back to the video edge in a window that is
    /// sized exactly to the video aspect.
    /// </summary>
    private void UpdateHudLayout()
    {
        if (HudLayer is null || StatusHud is null || HudChips is null || HintBar is null ||
            HudLayer.Visibility != Visibility.Visible)
        {
            return;
        }

        var surfaceWidth = RootGrid.ActualWidth;
        var surfaceHeight = RootGrid.ActualHeight;
        if (surfaceWidth <= 0 || surfaceHeight <= 0)
        {
            return;
        }

        var video = GetVideoViewport(surfaceWidth, surfaceHeight);

        // Status line: start with every cell, then drop the least useful ones until it fits.
        HudOriginText.Visibility = HudOriginText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        HudTitleDivider.Visibility = HudOriginText.Visibility;
        SetHudCellVisible(HudFpsCell, HudFpsDivider, visible: true);
        SetHudCellVisible(HudResCell, HudResDivider, visible: true);
        SetHudCellVisible(HudBitrateCell, HudBitrateDivider, visible: true);
        SetHudCellVisible(HudLatencyCell, HudLatencyDivider, visible: true);
        HudOriginText.MaxWidth = Math.Max(60, Math.Min(210, surfaceWidth - 160));
        // The clamp from the previous pass must not leak into the measurement, otherwise the line
        // looks like it already fits and never drops a cell.
        StatusHud.MaxWidth = double.PositiveInfinity;

        var statusSize = MeasureHud(StatusHud);
        var statusSlot = HudLayout.PlaceStatusLine(
            video,
            surfaceWidth,
            surfaceHeight,
            1.0,
            statusSize.Width,
            statusSize.Height);
        var padding = StatusHud.Padding.Left + StatusHud.Padding.Right;
        var maxContent = Math.Max(0, statusSlot.Width - padding);
        DropHudCellsUntil(
            () => MeasureHud(StatusHud).Width - padding <= maxContent,
            (HudOriginText, HudTitleDivider),
            (HudLatencyCell, HudLatencyDivider),
            (HudBitrateCell, HudBitrateDivider),
            (HudResCell, HudResDivider));
        statusSize = MeasureHud(StatusHud);

        ApplyHudSlot(StatusHud, statusSlot);
        StatusHud.MaxWidth = Math.Max(0, statusSlot.Width);
        StatusHud.Background = statusSlot.Docked ? Brushes.Transparent : HudScrimBrush;

        // Chips: right-aligned; the keymap loadout is dropped before the help chip.
        HudChips.Visibility = Visibility.Visible;
        var modeWanted = surfaceWidth >= 560 && HudModeText.Text.Length > 0;
        HudModeBadge.Visibility = modeWanted ? Visibility.Visible : Visibility.Collapsed;
        var chipsSize = MeasureHud(HudChips);
        var chipsSlot = HudLayout.PlaceChipCluster(
            video,
            surfaceWidth,
            surfaceHeight,
            1.0,
            chipsSize.Width,
            chipsSize.Height);
        if (modeWanted && chipsSize.Width > chipsSlot.Width)
        {
            HudModeBadge.Visibility = Visibility.Collapsed;
            chipsSize = MeasureHud(HudChips);
            chipsSlot = HudLayout.PlaceChipCluster(
                video,
                surfaceWidth,
                surfaceHeight,
                1.0,
                chipsSize.Width,
                chipsSize.Height);
        }

        var chipsLeft = chipsSlot.Left + Math.Max(0, chipsSlot.Width - chipsSize.Width);
        var statusRect = new Rect(statusSlot.Left, statusSlot.Top, statusSize.Width, statusSize.Height);
        var chipsRect = new Rect(chipsLeft, chipsSlot.Top, chipsSize.Width, chipsSize.Height);
        statusRect.Inflate(3, 3);
        var chipsCollide = statusRect.IntersectsWith(chipsRect);
        HudChips.Visibility = chipsCollide ? Visibility.Collapsed : Visibility.Visible;
        Canvas.SetLeft(HudChips, chipsLeft);
        Canvas.SetTop(HudChips, chipsSlot.Top);

        // One-time shortcut strip: docked at the bottom when there is a bar, otherwise a single
        // translucent line that trims the text to the video width.
        HintText.Text = surfaceWidth switch
        {
            < 540 => "F1 · F2 · F3 · F11 · Alt+H",
            < 820 => "F1 帮助 · F2 日志 · F3 设置 · F11 全屏 · Alt+H HUD",
            _ => ShortcutHint,
        };
        HintBar.MaxWidth = double.PositiveInfinity;
        HintText.MaxWidth = double.PositiveInfinity;
        var hintSize = MeasureHud(HintBar);
        var hintSlot = HudLayout.PlaceHint(video, surfaceWidth, surfaceHeight, 1.0, hintSize.Width, hintSize.Height);
        HintText.MaxWidth = Math.Max(60, hintSlot.Width - 96);
        ApplyHudSlot(HintBar, hintSlot);
        HintBar.MaxWidth = Math.Max(0, hintSlot.Width);
        HintBar.Background = hintSlot.Docked ? Brushes.Transparent : HudScrimBrush;
    }

    private static Size MeasureHud(FrameworkElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize;
    }

    private static void ApplyHudSlot(FrameworkElement element, HudSlot slot)
    {
        Canvas.SetLeft(element, slot.Left);
        Canvas.SetTop(element, slot.Top);
    }

    private static void SetHudCellVisible(FrameworkElement cell, FrameworkElement divider, bool visible)
    {
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        cell.Visibility = visibility;
        divider.Visibility = visibility;
    }

    private static void DropHudCellsUntil(
        Func<bool> fits,
        params (FrameworkElement Cell, FrameworkElement Divider)[] groups)
    {
        foreach (var (cell, divider) in groups)
        {
            if (fits())
            {
                return;
            }

            SetHudCellVisible(cell, divider, visible: false);
        }
    }

    /// <summary>Aspect-fitted video rectangle inside the window client area (DIPs).</summary>
    private ViewportRect GetVideoViewport(double surfaceWidth, double surfaceHeight)
    {
        var aspect = _videoAspect > 0
            ? _videoAspect
            : surfaceWidth / Math.Max(1, surfaceHeight);
        var width = Math.Min(surfaceWidth, surfaceHeight * aspect);
        var height = width / aspect;
        return new ViewportRect(
            (surfaceWidth - width) / 2,
            (surfaceHeight - height) / 2,
            width,
            height);
    }

    private static Brush CreateHudScrimBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0xB8, 0x05, 0x08, 0x0C));
        brush.Freeze();
        return brush;
    }

    /// <summary>Feeds the Direct2D HUD. Runs at the status-timer rate (2 Hz); the GPU only redraws it.</summary>
    private void UpdateSwapChainHud(HudPresentation hud)
    {
        var hint = RootGrid.ActualWidth switch
        {
            < 540 => "F1 · F2 · F3 · F11 · Alt+H",
            < 820 => "F1 帮助 · F2 日志 · F3 设置 · F11 全屏 · Alt+H HUD",
            _ => ShortcutHint,
        };

        _swapChainPresenter!.UpdateHud(new HudSnapshot(
            Title: hud.Origin,
            Notice: _keymapEditing ? null : TakeHudNotice(),
            Hint: _hudVisible && !_keymapEditing && _shortcutStripVisible ? hint : null,
            Visible: _hudVisible && !_keymapEditing,
            DpiScale: VisualTreeHelper.GetDpi(this).DpiScaleX,
            Overlay: BuildHudOverlay(),
            Metrics: hud.Metrics,
            Mode: hud.Mode));
    }

    private string? TakeHudNotice()
    {
        if (_hudNotice is null)
        {
            return null;
        }

        if (Stopwatch.GetElapsedTime(_hudNoticeTimestamp) > TimeSpan.FromSeconds(4))
        {
            _hudNotice = null;
            return null;
        }

        return _hudNotice;
    }

    /// <summary>Builds (and caches) the keymap markers passed to the D2D HUD.</summary>
    private IReadOnlyList<HudOverlayItem>? BuildHudOverlay()
    {
        if (!_keymapOverlayVisible || _keymapEditing)
        {
            return null;
        }
        var profile = _input.CurrentCompiledProfile;
        if (profile is null)
        {
            _hudOverlayProfile = null;
            _hudOverlayItems = null;
            return null;
        }

        if (!ReferenceEquals(profile, _hudOverlayProfile))
        {
            _hudOverlayProfile = profile;
            _hudOverlayItems = KeymapOverlayBuilder.Build(profile, includeLook: true, includeLookRange: false)
                .Select(item => new HudOverlayItem(
                    item.At.X,
                    item.At.Y,
                    item.Label,
                    item.Kind switch
                    {
                        KeymapOverlayKind.Joystick => HudOverlayShape.Ring,
                        KeymapOverlayKind.Look => HudOverlayShape.Look,
                        KeymapOverlayKind.Swipe => HudOverlayShape.Path,
                        _ => HudOverlayShape.Button,
                    },
                    item.RadiusX,
                    item.RadiusY,
                    item.To?.X ?? double.NaN,
                    item.To?.Y ?? double.NaN,
                    item.Width,
                    item.Height,
                    item.Caption,
                    item.Radius))
                .ToList();
        }

        return _hudOverlayItems;
    }

    private void RefreshKeymapOverlay(bool force)
    {
        if (force)
        {
            _hudOverlayProfile = null;
            _hudOverlayItems = null;
        }

        RefreshKeymapOverlayVisuals();
    }

    /// <summary>
    /// Draws the WPF keymap overlay when the D3DImage renderer is in use. Markers are high-contrast
    /// chips (dark fill, bright outline, white label) so they stay readable over a bright frame.
    /// </summary>
    private void RefreshKeymapOverlayVisuals()
    {
        if (KeymapOverlayCanvas is null)
        {
            return;
        }

        KeymapOverlayCanvas.Children.Clear();
        KeymapOverlayCanvas.Visibility = Visibility.Collapsed;
        if (_keymapEditing || _swapChainPresenter is not null || _presenter is null)
        {
            return;
        }

        var items = BuildHudOverlay();
        var videoWidth = _presenter.VideoWidth;
        var videoHeight = _presenter.VideoHeight;
        if (items is null || items.Count == 0 || videoWidth <= 0 || videoHeight <= 0)
        {
            return;
        }

        var viewWidth = RootGrid.ActualWidth;
        var viewHeight = RootGrid.ActualHeight;
        if (viewWidth <= 0 || viewHeight <= 0)
        {
            return;
        }

        var scale = Math.Min(viewWidth / videoWidth, viewHeight / videoHeight);
        var drawWidth = videoWidth * scale;
        var drawHeight = videoHeight * scale;
        var left = (viewWidth - drawWidth) / 2;
        var top = (viewHeight - drawHeight) / 2;

        foreach (var item in items)
        {
            var x = left + item.X * drawWidth;
            var y = top + item.Y * drawHeight;
            var radiusX = item.RadiusX * drawWidth;
            var radiusY = item.RadiusY * drawHeight;
            var color = OverlayColor(item.Shape);
            var brush = new SolidColorBrush(color);
            brush.Freeze();

            switch (item.Shape)
            {
                case HudOverlayShape.Ring:
                    var ringX = radiusX;
                    var ringY = radiusY;
                    if (item.Radius > 0)
                    {
                        ringX = ringY = item.Radius * Math.Min(drawWidth, drawHeight);
                    }

                    if (ringX > 0 && ringY > 0)
                    {
                        AddOverlayEllipse(x, y, ringX, ringY, brush, dashed: false);
                    }

                    break;

                case HudOverlayShape.Look:
                    if (radiusX > 0 && radiusY > 0)
                    {
                        AddOverlayEllipse(x, y, radiusX, radiusY, brush, dashed: true);
                    }

                    break;

                case HudOverlayShape.Path:
                    if (item.HasTarget)
                    {
                        var toX = left + item.ToX * drawWidth;
                        var toY = top + item.ToY * drawHeight;
                        AddOverlayPath(x, y, toX, toY, brush);
                        AddOverlayDot(toX, toY, brush);
                    }

                    break;
            }

            // The look cap is anchored at cursorAt (already in item.X); never offset it from the
            // range circle. With includeLookRange=false the circle has zero radii and only this
            // cap remains in the live projection.
            AddOverlayKeyCap(
                item.KeyCaption,
                x,
                y,
                brush,
                item.HasBox ? item.Width * drawWidth : 0,
                item.HasBox ? item.Height * drawHeight : 0,
                item.Shape == HudOverlayShape.Button ? 34 : 30,
                item.Shape == HudOverlayShape.Button,
                new Rect(left, top, drawWidth, drawHeight));
        }

        KeymapOverlayCanvas.Visibility = Visibility.Visible;
    }

    private static Color OverlayColor(HudOverlayShape shape) => shape switch
    {
        HudOverlayShape.Ring => Color.FromRgb(0xF4, 0xC9, 0x6B),
        HudOverlayShape.Look => Color.FromRgb(0x5C, 0xC8, 0xFF),
        HudOverlayShape.Path => Color.FromRgb(0xC8, 0xA8, 0xFF),
        _ => Color.FromRgb(0x8C, 0xF0, 0xB0),
    };

    private void AddOverlayEllipse(double x, double y, double radiusX, double radiusY, Brush brush, bool dashed)
    {
        var halo = new Ellipse
        {
            Width = radiusX * 2,
            Height = radiusY * 2,
            Stroke = new SolidColorBrush(Color.FromArgb(0xB0, 0x00, 0x00, 0x00)),
            StrokeThickness = dashed ? 3.5 : 4.5,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(halo, x - radiusX);
        Canvas.SetTop(halo, y - radiusY);
        KeymapOverlayCanvas.Children.Add(halo);

        var ellipse = new Ellipse
        {
            Width = radiusX * 2,
            Height = radiusY * 2,
            Stroke = brush,
            StrokeThickness = dashed ? 1.6 : 2,
            StrokeDashArray = dashed ? [5, 4] : null,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(ellipse, x - radiusX);
        Canvas.SetTop(ellipse, y - radiusY);
        KeymapOverlayCanvas.Children.Add(ellipse);
    }

    private void AddOverlayDot(double x, double y, Brush brush)
    {
        var halo = new Ellipse
        {
            Width = 13,
            Height = 13,
            Fill = new SolidColorBrush(Color.FromArgb(0xC0, 0x00, 0x00, 0x00)),
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(halo, x - 6.5);
        Canvas.SetTop(halo, y - 6.5);
        KeymapOverlayCanvas.Children.Add(halo);

        var dot = new Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = brush,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(dot, x - 4);
        Canvas.SetTop(dot, y - 4);
        KeymapOverlayCanvas.Children.Add(dot);
    }

    private void AddOverlayPath(double x1, double y1, double x2, double y2, Brush brush)
    {
        KeymapOverlayCanvas.Children.Add(new Line
        {
            X1 = x1,
            Y1 = y1,
            X2 = x2,
            Y2 = y2,
            Stroke = new SolidColorBrush(Color.FromArgb(0xB0, 0x00, 0x00, 0x00)),
            StrokeThickness = 4.5,
            IsHitTestVisible = false,
        });

        KeymapOverlayCanvas.Children.Add(new Line
        {
            X1 = x1,
            Y1 = y1,
            X2 = x2,
            Y2 = y2,
            Stroke = brush,
            StrokeThickness = 2,
            StrokeDashArray = [4, 3],
            IsHitTestVisible = false,
        });
    }

    /// <summary>
    /// Draws one mapping point as a keycap containing the trigger key (C, M1, M2,
    /// WASD, …). Buttons use a squircle; joystick/look markers stay circular. Diameter follows the
    /// optional <c>box</c> (smaller side) so the overlay stays proportional to the video.
    /// </summary>
    private void AddOverlayKeyCap(
        string text,
        double centerX,
        double centerY,
        Brush border,
        double boxWidth,
        double boxHeight,
        double fallback,
        bool squared,
        Rect videoRect)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var diameter = boxWidth > 0 && boxHeight > 0
            ? Math.Min(boxWidth, boxHeight)
            : fallback;
        diameter = Math.Clamp(diameter, fallback - 6, 56);

        var cap = CreateOverlayKeyCap(text, border, diameter, squared);
        KeymapOverlayCanvas.Children.Add(cap);
        var left = Math.Clamp(
            centerX - diameter / 2,
            videoRect.Left + 2,
            Math.Max(videoRect.Left + 2, videoRect.Right - diameter - 2));
        var top = Math.Clamp(
            centerY - diameter / 2,
            videoRect.Top + 2,
            Math.Max(videoRect.Top + 2, videoRect.Bottom - diameter - 2));
        Canvas.SetLeft(cap, left);
        Canvas.SetTop(cap, top);
    }

    private static Grid CreateOverlayKeyCap(string text, Brush border, double diameter, bool squared)
    {
        var grid = new Grid
        {
            Width = diameter,
            Height = diameter,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 7,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.85,
            },
        };

        var glass = new LinearGradientBrush(
            Color.FromArgb(0xD9, 0x0B, 0x11, 0x18),
            Color.FromArgb(0xD9, 0x14, 0x1C, 0x26),
            new Point(0, 0),
            new Point(0, 1));
        glass.Freeze();

        if (squared)
        {
            var corner = Math.Max(7, diameter * 0.24);
            grid.Children.Add(new Border
            {
                Background = glass,
                BorderBrush = border,
                BorderThickness = new Thickness(1.8),
                CornerRadius = new CornerRadius(corner),
            });
            grid.Children.Add(new Border
            {
                Margin = new Thickness(3),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x3A, 0xF8, 0xFA, 0xFC)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(Math.Max(4, corner - 3)),
            });
        }
        else
        {
            grid.Children.Add(new Ellipse
            {
                Fill = glass,
                Stroke = border,
                StrokeThickness = 2,
            });
            grid.Children.Add(new Ellipse
            {
                Margin = new Thickness(3),
                Stroke = new SolidColorBrush(Color.FromArgb(0x30, 0xF8, 0xFA, 0xFC)),
                StrokeThickness = 1,
            });
        }

        grid.Children.Add(new Viewbox
        {
            Margin = new Thickness(diameter * 0.2),
            Stretch = Stretch.Uniform,
            Child = new TextBlock
            {
                Text = text,
                FontFamily = new FontFamily("Cascadia Mono, Microsoft YaHei UI, Segoe UI"),
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0xF4, 0xF8, 0xFC)),
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        return grid;
    }

    private (double Decode, double Present) UpdateHudFps(VideoStatsSnapshot stats)
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastHudTimestamp != 0)
        {
            var seconds = Stopwatch.GetElapsedTime(_lastHudTimestamp, now).TotalSeconds;
            if (seconds >= 0.2)
            {
                var decode = (stats.DecodedFrames - _lastHudDecoded) / seconds;
                var present = (stats.PresentedFrames - _lastHudPresented) / seconds;
                _hudDecodeFps = _hudDecodeFps <= 0 ? decode : _hudDecodeFps * 0.6 + decode * 0.4;
                _hudPresentFps = _hudPresentFps <= 0 ? present : _hudPresentFps * 0.6 + present * 0.4;
            }
        }

        _lastHudTimestamp = now;
        _lastHudDecoded = stats.DecodedFrames;
        _lastHudPresented = stats.PresentedFrames;

        var elapsed = stats.Elapsed.TotalSeconds;
        var decodeFallback = elapsed > 0 ? stats.DecodedFrames / elapsed : 0;
        var presentFallback = elapsed > 0 ? stats.PresentedFrames / elapsed : 0;
        return (
            _hudDecodeFps > 0 ? _hudDecodeFps : decodeFallback,
            _hudPresentFps > 0 ? _hudPresentFps : presentFallback);
    }

    /// <summary>
    /// Writes a windowed (5 s) performance sample to the log. Packet/decode/present rates together
    /// show whether frames are lost in transport/decoding or were simply never produced upstream.
    /// </summary>
    private void LogIntervalStats(VideoStatsSnapshot stats)
    {
        var now = Stopwatch.GetTimestamp();
        if (_lastStatsTimestamp == 0)
        {
            _lastStatsTimestamp = now;
            _lastStatsPackets = stats.Packets;
            _lastStatsDecoded = stats.DecodedFrames;
            _lastStatsPresented = stats.PresentedFrames;
            return;
        }

        var elapsed = Stopwatch.GetElapsedTime(_lastStatsTimestamp, now);
        if (elapsed < TimeSpan.FromSeconds(5))
        {
            return;
        }

        var packets = stats.Packets - _lastStatsPackets;
        var decoded = stats.DecodedFrames - _lastStatsDecoded;
        var presented = stats.PresentedFrames - _lastStatsPresented;
        _lastStatsTimestamp = now;
        _lastStatsPackets = stats.Packets;
        _lastStatsDecoded = stats.DecodedFrames;
        _lastStatsPresented = stats.PresentedFrames;

        if (packets <= 0)
        {
            return;
        }

        var seconds = elapsed.TotalSeconds;
        var target = _effective.MaxFps > 0 ? $"{_effective.MaxFps:0.###} fps" : "不限";
        var audioSuffix = string.Empty;
        if (_connection?.AudioStatistics is { } audioStatistics)
        {
            var audio = audioStatistics.Snapshot();
            var av = EstimateAvOffset(audio);
            var avText = double.IsFinite(av) ? $" · A/V {av:+0;-0;0} ms" : string.Empty;
            audioSuffix =
                $" · audio {audio.BitrateMbps:0.00} Mbps · buffer {audio.BufferMs}/{audio.TargetBufferMs} ms" +
                $" · drop {audio.DroppedMs:0} ms{avText}";
        }

        var controlSuffix = string.Empty;
        if (_connection?.Control is { } control)
        {
            var queued = control.QueuedMessages;
            var controlDelta = Math.Max(0, queued - _lastControlQueued);
            _lastControlQueued = queued;
            controlSuffix =
                $" · ctl {controlDelta / seconds:0.0}/s · pending {control.PendingMessages}" +
                $" · drop {control.DroppedMessages}";
        }

        // Raw Input arrives at the mouse report rate; look MOVEs are injected on those events
        // (capped at 250 Hz). Two numbers make a stutter observable: if raw is high but look is
        // near zero, look is being throttled/dropped; if both are low, the events never arrived.
        var inputSuffix = string.Empty;
        var inputSample = _input.TakeInputRateSample();
        if (inputSample.RawMouseEvents > 0 || inputSample.Look.Moves > 0)
        {
            inputSuffix =
                $" · raw {inputSample.RawMouseEvents / seconds:0}/s · look {inputSample.Look.Moves / seconds:0}/s";
            if (inputSample.Look.Recenters > 0)
            {
                inputSuffix += $" · 重按 {inputSample.Look.Recenters / seconds:0.0}/s";
            }
        }

        AppendLog(
            $"stats: decode {decoded / seconds:0.0} fps · present {presented / seconds:0.0} fps · " +
            $"packets {packets / seconds:0.0} fps · {stats.BitrateMbps:0.0} Mbps · " +
            $"{stats.Width}x{stats.Height} · avg {stats.AverageDecodeMs:0.00} ms · " +
            $"render {stats.AverageRenderMs:0.00} ms · target {target}{audioSuffix}{controlSuffix}{inputSuffix}");
    }

    private void ScheduleSnapshot()
    {
        if (string.IsNullOrWhiteSpace(_options.SnapshotPath))
        {
            return;
        }

        var delay = Math.Max(100, _options.SnapshotDelayMs);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delay) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            try
            {
                _presenter?.RequestSnapshot(_options.SnapshotPath);
                AppendLog("snapshot requested -> " + _options.SnapshotPath);
            }
            catch (Exception ex)
            {
                AppendLog("snapshot error: " + ex.Message);
            }
        };
        timer.Start();
    }

    private void ScheduleExit()
    {
        if (_options.ExitAfterSeconds <= 0 || _exitScheduled)
        {
            return;
        }

        _exitScheduled = true;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_options.ExitAfterSeconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            AppendLog("exit-after elapsed");
            Close();
        };
        timer.Start();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (_keymapEditing)
        {
            // Defensive fallback for hosts that embed the editor in this window (the old Popup
            // host): swallowing a focused field's KeyDown would cancel the text input WPF derives
            // from the key (digits were the visible casualty).
            if (KeymapEditLayer.IsEditingTextField)
            {
                return;
            }

            var editingKey = KeyEventHelper.EffectiveKey(e);
            if (editingKey == Key.F4 && (Keyboard.Modifiers & ModifierKeys.Alt) != 0)
            {
                return;
            }

            e.Handled = true;
            return;
        }

        // Alt combinations arrive as Key.System; IME composition arrives as Key.ImeProcessed.
        // Resolve both so local shortcuts keep working regardless of the active IME.
        var key = KeyEventHelper.EffectiveKey(e);
        switch (key)
        {
            case Key.Escape:
                if (_helpVisible)
                {
                    _helpVisible = false;
                    HelpOverlay.Visibility = Visibility.Collapsed;
                    UpdateOverlays();
                }
                else if (_logVisible)
                {
                    ToggleLog();
                }
                else if (_isFullscreen)
                {
                    ExitFullscreen();
                }

                // Esc never closes the mirror window: it only dismisses the overlays above and
                // leaves fullscreen. Close the window with Alt+F4 or the title bar instead.
                e.Handled = true;
                break;
            case Key.F1:
                _helpVisible = !_helpVisible;
                if (_helpVisible)
                {
                    _input.ReleaseAll();
                }

                HelpOverlay.Visibility = _helpVisible ? Visibility.Visible : Visibility.Collapsed;
                UpdateOverlays();
                e.Handled = true;
                break;
            case Key.F2:
                ToggleLog();
                e.Handled = true;
                break;
            case Key.F3:
                OpenSettings();
                e.Handled = true;
                break;
            case Key.F11:
                ToggleFullscreen();
                e.Handled = true;
                break;
            case Key.H when (Keyboard.Modifiers & ModifierKeys.Alt) != 0:
                ToggleHud();
                e.Handled = true;
                break;
            case Key.OemOpenBrackets:
                AdjustVolume(-10);
                e.Handled = true;
                break;
            case Key.OemCloseBrackets:
                AdjustVolume(10);
                e.Handled = true;
                break;
        }
    }

    private void OpenSettings()
    {
        var app = Application.Current as App;
        if (app is null)
        {
            return;
        }

        _input.ReleaseAll();
        var sessionActive = _connection is not null || _source is not null;
        var result = app.ShowSettings(this, sessionActive);
        if (result is null || !result.Saved)
        {
            return;
        }

        ApplySavedSettings(result.ApplyNow);
    }

    // ---- M6.2 in-place keymap editing ------------------------------------------------------------

    private void ToggleKeymapEditMode()
    {
        if (_keymapEditing)
        {
            TryExitKeymapEditMode();
        }
        else
        {
            EnterKeymapEditMode();
        }
    }

    /// <summary>
    /// Opens the in-place editor in a transparent owned window above the live mirror. Input
    /// injection stays suspended until the editor closes, but the video keeps decoding/presenting
    /// behind the transparent layer.
    /// </summary>
    private void EnterKeymapEditMode()
    {
        if (_keymapEditing)
        {
            return;
        }

        if (ErrorOverlay.Visibility == Visibility.Visible)
        {
            ShowToast("当前投屏有错误提示，请先处理错误再编辑键位", 4);
            return;
        }

        var videoWidth = _presenter?.VideoWidth ?? 0;
        var videoHeight = _presenter?.VideoHeight ?? 0;
        if (_presenter is null || videoWidth <= 0 || videoHeight <= 0)
        {
            ShowToast("还没有投屏画面；请先连接设备或打开录制，再编辑键位", 4);
            return;
        }

        var directory = _effective.KeymapDirectory ?? AppPaths.KeymapsDirectory;
        KeymapDefaults.EnsureSeeded(directory, AppendLog);
        var initial = ResolveInitialKeymapPath(directory);

        _input.ReleaseAll();
        HideControlBar();
        _helpVisible = false;
        HelpOverlay.Visibility = Visibility.Collapsed;
        _logVisible = false;
        LogPanel.Visibility = Visibility.Collapsed;

        _keymapEditing = true;
        _keymapEditorDialogDepth = 0;
        // The editor's name/comment fields keep the user's IME while the mirror is inactive.
        EnglishInputLock.Restore();
        _keymapPreviewProfile = null;
        _keymapPreviewNotice = null;
        _keymapPreviewSource = initial ?? "<editor>";
        _keymapPreviewTimer?.Stop();
        _input.BeginKeymapPreview();
        HudLayer.Visibility = Visibility.Collapsed;
        ShowKeymapEditor(focus: false, force: true);

        if (!KeymapEditLayer.Open(directory, initial, (videoWidth, videoHeight)))
        {
            _keymapEditing = false;
            _input.CancelKeymapPreview();
            HideKeymapEditor();
            return;
        }

        KeymapEditLayer.FocusEditor();
        UpdateKeymapEditorLayout();
        RefreshKeymapOverlayVisuals();
        AppendLog("keymap edit: enter " + (initial ?? "<new profile>"));
        KeymapEditLayer.Notify("工作副本编辑：属性修改即时生效，保存后才写回原文件");
    }

    /// <summary>
    /// Shows the editor window only while the mirror window is active. The editor is a transparent,
    /// topmost owned window, so it must be hidden when the app goes to the background, is
    /// minimized, or a modal dialog needs the foreground.
    /// </summary>
    private void ShowKeymapEditor(bool focus, bool force = false)
    {
        if (!_keymapEditing ||
            _keymapEditorDialogDepth > 0 ||
            (!force && !IsActive) ||
            WindowState == WindowState.Minimized)
        {
            return;
        }

        UpdateKeymapEditorLayout();
        KeymapEditLayer.Visibility = Visibility.Visible;
        if (!_keymapEditWindow.IsVisible)
        {
            // Owner can only be assigned once the mirror window is shown; it keeps the editor above
            // the video and makes it close with the mirror.
            _keymapEditWindow.Owner ??= this;
            _keymapEditWindow.Show();
        }

        if (focus)
        {
            KeymapEditLayer.FocusEditor();
        }
    }

    /// <summary>
    /// Hides the editor window when another application becomes foreground. Menus, key drop-downs
    /// and modal dialogs are other HWNDs of this process, so they must not close the editor.
    /// </summary>
    private void CheckEditorForeground()
    {
        if (!_keymapEditing || _keymapEditorDialogDepth > 0 || !_keymapEditWindow.IsVisible)
        {
            return;
        }

        var foreground = WindowFocus.ForegroundWindow;
        if (foreground == IntPtr.Zero)
        {
            return; // activation transition; the next report resolves it
        }

        var main = _hwndSource?.Handle ?? IntPtr.Zero;
        var editor = _keymapEditWindow.Handle;
        if (foreground == main || foreground == editor)
        {
            return;
        }

        if (WindowFocus.ForegroundProcessId == Environment.ProcessId)
        {
            return; // context menu / key picker / dialog owned by this app
        }

        HideKeymapEditor();
    }

    private void HideKeymapEditor()
    {
        if (_keymapEditWindow.IsVisible)
        {
            _keymapEditWindow.Hide();
        }
    }

    private void BeginKeymapEditDialog()
    {
        _keymapEditorDialogDepth++;
        if (_keymapEditorDialogDepth == 1)
        {
            HideKeymapEditor();
        }
    }

    private void EndKeymapEditDialog()
    {
        if (_keymapEditorDialogDepth == 0)
        {
            return;
        }

        _keymapEditorDialogDepth--;
        if (_keymapEditorDialogDepth == 0)
        {
            // Restore after the dialog's own activation messages have been processed. The mirror
            // window may still be inactive because the editor window owned the foreground before
            // the dialog, so allow an explicit restore for our own process.
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    if (!_keymapEditing)
                    {
                        return;
                    }

                    var foreground = WindowFocus.ForegroundWindow;
                    if (foreground == IntPtr.Zero ||
                        foreground == _hwndSource?.Handle ||
                        foreground == _keymapEditWindow.Handle ||
                        WindowFocus.ForegroundProcessId == Environment.ProcessId)
                    {
                        ShowKeymapEditor(focus: true, force: true);
                    }
                }),
                DispatcherPriority.Input);
        }
    }

    /// <summary>Keeps the editor window exactly over the mirror client area (DPI/window/fullscreen).</summary>
    private void UpdateKeymapEditorLayout()
    {
        if (_keymapEditWindow is null || RootGrid is null)
        {
            return;
        }

        var width = RootGrid.ActualWidth;
        var height = RootGrid.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            width = Math.Max(1, ActualWidth);
            height = Math.Max(1, ActualHeight);
        }

        KeymapEditLayer.Width = width;
        KeymapEditLayer.Height = height;

        if (PresentationSource.FromVisual(this) is null)
        {
            return; // not laid out yet; the next size/location change re-runs this
        }

        // The editor window is a separate top-level HWND: place it over the mirror client area in
        // screen coordinates. A borderless Window's outer bounds equal its client bounds, so the
        // video and the editor share the same origin and scale in both windowed and fullscreen.
        var dpi = VisualTreeHelper.GetDpi(this);
        var origin = PointToScreen(new Point(0, 0));
        _keymapEditWindow.Left = origin.X / dpi.DpiScaleX;
        _keymapEditWindow.Top = origin.Y / dpi.DpiScaleY;
        _keymapEditWindow.Width = width;
        _keymapEditWindow.Height = height;
    }

    private void TryExitKeymapEditMode()
    {
        if (!_keymapEditing)
        {
            return;
        }

        if (!KeymapEditLayer.ConfirmClose())
        {
            return;
        }

        ExitKeymapEditMode();
    }

    private void ExitKeymapEditMode(bool showToast = true)
    {
        if (!_keymapEditing)
        {
            return;
        }

        _keymapEditing = false;
        _keymapEditorDialogDepth = 0;
        _keymapPreviewProfile = null;
        _keymapPreviewNotice = null;
        _keymapPreviewTimer?.Stop();
        _input.CancelKeymapPreview();
        HideKeymapEditor();
        KeymapEditLayer.Close();
        if (_hwndSource is { } source)
        {
            // The editor window owned Win32 focus/foreground; give both back so F1/F2/… still work.
            WindowFocus.Activate(source.Handle);
            WindowFocus.Set(source.Handle);
        }

        RefreshKeymapOverlay(force: true);
        ApplyHudVisibility();

        Focus();
        EnsureMirrorInputLanguage();
        AppendLog("keymap edit: exit");
        if (showToast)
        {
            ShowToast("已退出键位编辑", 2);
        }
    }

    private void OnKeymapEditLayerSaved(string path)
    {
        _keymapPreviewTimer?.Stop();
        _keymapPreviewProfile = null;
        _keymapPreviewNotice = null;
        _keymapPreviewSource = path;

        var outcome = ApplyEditedKeymap(path);
        if (outcome.Applied)
        {
            // The saved file is now the restore point for the rest of this edit session.
            _input.CommitKeymapPreview();
        }
        else
        {
            KeymapEditLayer.Notify("已保存；当前投屏未应用：" + (outcome.Error ?? "控制通道未连接"));
        }

        RefreshKeymapOverlay(force: true);
    }

    /// <summary>Receives every working-copy change from the in-place editor and debounces preview compiles.</summary>
    private void OnKeymapEditProfileChanged(KeymapProfile profile)
    {
        if (!_keymapEditing)
        {
            return;
        }

        _keymapPreviewProfile = profile;
        _keymapPreviewSource = KeymapEditLayer.FilePath ?? "<editor>";
        if (_keymapPreviewTimer is null)
        {
            _keymapPreviewTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(300),
            };
            _keymapPreviewTimer.Tick += (_, _) => FlushKeymapPreview();
        }

        _keymapPreviewTimer.Stop();
        _keymapPreviewTimer.Start();
    }

    private void FlushKeymapPreview()
    {
        _keymapPreviewTimer?.Stop();
        var profile = _keymapPreviewProfile;
        _keymapPreviewProfile = null;
        if (!_keymapEditing || profile is null)
        {
            return;
        }

        if (!_input.IsActive)
        {
            NotifyKeymapPreview("未连接控制通道：编辑只改工作副本，保存后下次投屏生效");
            return;
        }

        var outcome = _input.PreviewKeymapProfile(profile, _keymapPreviewSource);
        if (outcome.Applied)
        {
            if (_keymapPreviewNotice is not null)
            {
                _keymapPreviewNotice = null;
                KeymapEditLayer.Notify("预览已恢复生效（尚未写回文件）");
            }

            return;
        }

        NotifyKeymapPreview("预览未应用：" + (outcome.Error ?? "配置校验未通过"));
    }

    private void NotifyKeymapPreview(string message)
    {
        if (string.Equals(_keymapPreviewNotice, message, StringComparison.Ordinal))
        {
            return;
        }

        _keymapPreviewNotice = message;
        KeymapEditLayer.Notify(message);
    }

    private string? ResolveInitialKeymapPath(string directory)
    {
        var initial = _input.ActiveKeymapPath;
        if (initial is null && !string.IsNullOrWhiteSpace(_effective.KeymapProfile))
        {
            var candidate = _effective.KeymapProfile.Trim();
            if (!Path.IsPathRooted(candidate))
            {
                candidate = Path.Combine(directory, candidate);
            }

            if (File.Exists(candidate))
            {
                initial = candidate;
            }
        }

        return initial ?? Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
            .Order(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    /// <summary>Applies a saved profile immediately and remembers it for the next launch.</summary>
    private KeymapApplyOutcome ApplyEditedKeymap(string path)
    {
        var outcome = _input.ApplyKeymapFile(path);
        if (outcome.Applied)
        {
            _settings.Mirror.KeymapProfile = path;
            _settings.Save();
            _effective = _effective with { KeymapProfile = path };
            AppendLog("keymap editor: applied " + path);
            if (_keymapEditing)
            {
                KeymapEditLayer.Notify("已保存并应用：" + Path.GetFileName(path));
            }
            else
            {
                ShowToast("键位已应用：" + Path.GetFileName(path), 3);
            }
        }
        else
        {
            AppendLog("keymap editor: apply rejected — " + (outcome.Error ?? "unknown"));
        }

        return outcome;
    }

    /// <summary>
    /// Applies persisted settings to the running mirror. Local audio/HUD settings take effect
    /// immediately; stream/decoder changes reconnect the device session without closing the window.
    /// </summary>
    private void ApplySavedSettings(bool applyNow)
    {
        var previous = _effective;
        var updated = EffectiveMirrorOptions.Resolve(_options, _settings);
        _input.ApplyOptions(updated);
        AppendLog("settings saved" + (applyNow ? " (apply-now)" : string.Empty));

        if (updated.ShowKeymapOverlay != _keymapOverlayVisible)
        {
            _keymapOverlayVisible = updated.ShowKeymapOverlay;
            _hudOverlayProfile = null;
            _hudOverlayItems = null;
            RefreshKeymapOverlayVisuals();
        }

        if (_connection is null || _options.File is not null)
        {
            // No live device session: keep _effective (it describes the running playback) until a
            // new mirror window is opened with the saved settings.
            ShowToast("设置已保存，下次投屏生效", 5);
            return;
        }

        var plan = EffectiveMirrorOptions.PlanFor(previous, updated);
        AppendLog(
            $"settings apply: plan={plan} · volume {updated.VolumePercent}% · " +
            $"muted={updated.Muted} · buffer {updated.AudioBufferMs} ms · " +
            $"applyNow={applyNow}");

        // Local playback and HUD visibility are always applied immediately.
        _connection.ApplyPlaybackSettings(updated.AudioBufferMs, updated.VolumePercent, updated.Muted);

        if (updated.ShowHud != previous.ShowHud)
        {
            _hudVisible = updated.ShowHud;
            ApplyHudVisibility();
        }

        if (!applyNow)
        {
            ShowToast("本地音频设置已生效；视频/连接参数下次投屏生效", 5);
            return;
        }

        switch (plan)
        {
            case SettingsApplyPlan.Reconnect:
                _effective = updated;
                // ApplyOptions restarts the device session, which disposes the current control
                // channel. Release held pointers/keys and drop the stale input attachment first;
                // the new session re-attaches input when its control channel is ready.
                DetachInput();
                _connection.ApplyOptions(updated);
                ShowToast("正在应用设置：重新连接设备…", 5);
                break;
            case SettingsApplyPlan.Live:
                _effective = updated;
                ShowToast("设置已应用", 3);
                break;
            case SettingsApplyPlan.NewWindow:
                ShowToast("音频设置已生效；呈现方式/垂直同步需重新打开投屏窗口", 6);
                break;
            default:
                ShowToast("设置已保存；启动全屏等选项下次投屏生效", 5);
                break;
        }
    }

    private void ShowToast(string message, int seconds = 4)
    {
        if (_keymapEditing)
        {
            // The edit toolbar already has a status line; a toast on top of it would overlap.
            KeymapEditLayer.Notify(message);
            return;
        }

        if (_swapChainPresenter is not null)
        {
            // The WPF toast cannot be drawn above the hosted video; show it in the D2D HUD.
            _hudNotice = message;
            _hudNoticeTimestamp = Stopwatch.GetTimestamp();
            return;
        }

        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;

        _toastTimer?.Stop();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _toastTimer = timer;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(_toastTimer, timer))
            {
                Toast.Visibility = Visibility.Collapsed;
            }
        };
        timer.Start();
    }

    private void ToggleLog()
    {
        _logVisible = !_logVisible;
        LogPanel.Visibility = _logVisible ? Visibility.Visible : Visibility.Collapsed;
        if (_logVisible)
        {
            _input.ReleaseAll();
        }

        ApplyHudVisibility();

        if (_logVisible)
        {
            UpdateLogUi();
            LogScroll.ScrollToEnd();
        }

        UpdateOverlays();
    }

    private void OnToggleLogClick(object sender, RoutedEventArgs e)
    {
        ToggleLog();
    }

    private void ToggleHud()
    {
        _hudVisible = !_hudVisible;
        ApplyHudVisibility();
        AppendLog("hud " + (_hudVisible ? "on" : "off"));
    }

    /// <summary>
    /// Applies the Alt+H / settings HUD state to the WPF overlays. The D2D renderer reads the same
    /// flag from <see cref="UpdateSwapChainHud"/>; both implementations hide the status line, the
    /// chip row and the shortcut strip together.
    /// </summary>
    private void ApplyHudVisibility()
    {
        if (_swapChainPresenter is not null)
        {
            return;
        }

        var hudAvailable = _firstFrame &&
                           !_keymapEditing &&
                           ErrorOverlay.Visibility != Visibility.Visible &&
                           LoadingPanel.Visibility != Visibility.Visible;
        var showHud = _hudVisible && hudAvailable;
        HudLayer.Visibility = showHud ? Visibility.Visible : Visibility.Collapsed;
        HintBar.Visibility = showHud && _shortcutStripVisible && !_logVisible
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (showHud)
        {
            UpdateHudLayout();
        }
    }

    /// <summary>
    /// Shows the one-time shortcut strip. It disappears on its own after a few seconds; the F1 chip
    /// in the HUD stays as the permanent affordance, so the bottom edge stays clear while playing.
    /// </summary>
    private void ShowShortcutStrip(double seconds = 9)
    {
        _shortcutStripVisible = true;
        if (_swapChainPresenter is null)
        {
            ApplyHudVisibility();
        }

        _shortcutStripTimer ??= CreateShortcutStripTimer();
        _shortcutStripTimer.Stop();
        _shortcutStripTimer.Interval = TimeSpan.FromSeconds(seconds);
        _shortcutStripTimer.Start();
    }

    private DispatcherTimer CreateShortcutStripTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background);
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _shortcutStripVisible = false;
            if (_swapChainPresenter is null)
            {
                ApplyHudVisibility();
            }
        };
        return timer;
    }

    private void AdjustVolume(int delta)
    {
        if (_connection?.Audio is not { } audio)
        {
            return;
        }

        var volume = Math.Clamp(audio.VolumePercent + delta, 0, 100);
        audio.ApplyPlaybackSettings(audio.BufferTargetMs, volume, audio.Muted);
        _settings.Mirror.VolumePercent = volume;
        _settings.Save();
        ShowToast($"音量 {volume}%", 2);
        AppendLog("audio volume " + volume + "%");
    }

    private void ToggleFullscreen()
    {
        if (_isFullscreen)
        {
            ExitFullscreen();
        }
        else
        {
            EnterFullscreen();
        }
    }

    /// <summary>
    /// Borderless fullscreen on the current monitor (never exclusive fullscreen, so Alt+Tab does
    /// not blank the screen). The video itself is letterboxed by the swap-chain presenter.
    /// </summary>
    private void EnterFullscreen()
    {
        if (_isFullscreen)
        {
            return;
        }

        try
        {
            _savedWindowStyle = WindowStyle;
            _savedResizeMode = ResizeMode;
            _savedWindowBounds = WindowState == WindowState.Maximized
                ? RestoreBounds
                : new Rect(Left, Top, ActualWidth, ActualHeight);
            _savedTopmost = Topmost;

            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;

            var monitor = WindowGeometry.GetMonitorPixelBounds(this);
            WindowGeometry.SetWindowPixelBounds(this, monitor);
            Topmost = true;
            _isFullscreen = true;
            UpdateDeviceDock();
            _fitToWorkArea = false;
            AppendLog($"fullscreen: {monitor.Width}x{monitor.Height} at {monitor.Left},{monitor.Top}");
        }
        catch (Exception ex)
        {
            AppendLog("fullscreen failed: " + ex.Message);
            _isFullscreen = false;
        }
    }

    private void ExitFullscreen()
    {
        if (!_isFullscreen)
        {
            return;
        }

        _isFullscreen = false;
        Topmost = _savedTopmost;
        WindowStyle = _savedWindowStyle;
        ResizeMode = _savedResizeMode;
        WindowState = WindowState.Normal;
        RestoreBoundsCore(_savedWindowBounds);
        UpdateDeviceDock();
        if (_videoAspect > 0)
        {
            ScheduleWindowFit();
        }

        AppendLog("fullscreen exit");
    }

    private void OnErrorPrimaryClick(object sender, RoutedEventArgs e)
    {
        if (_options.File is not null)
        {
            Close();
            return;
        }

        ((App)Application.Current).SwitchToManager();
    }

    private void OnDependencyDownloadClick(object sender, RoutedEventArgs e)
    {
        var ready = ((App)Application.Current).ShowDependencySetup(this);
        if (!ready)
        {
            return;
        }

        ErrorDependencyButton.Visibility = Visibility.Collapsed;
        ErrorHint.Text = "依赖已就绪，请返回设备管理器重新投屏。";
        AppendLog("dependencies ready; retry the mirror from the device manager");
    }

    private static bool IsMissingDependency(FileNotFoundException exception)
    {
        return exception.Message.Contains("FFmpeg", StringComparison.OrdinalIgnoreCase) ||
               exception.Message.Contains("scrcpy-server", StringComparison.OrdinalIgnoreCase);
    }

    private async void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_keymapEditing && !KeymapEditLayer.ConfirmClose())
        {
            e.Cancel = true;
            return;
        }

        if (_keymapEditing)
        {
            ExitKeymapEditMode(showToast: false);
        }

        if (_shutdownStarted)
        {
            return;
        }

        // Wait asynchronously so the dispatcher can still service pending presenter resizes;
        // blocking the UI thread here could deadlock the decode thread on Dispatcher.Invoke.
        e.Cancel = true;
        _shutdownStarted = true;
        AppendLog("closing");
        _statusTimer.Stop();
        _toastTimer?.Stop();
        _cts.Cancel();
        _input.ReleaseAll();
        DetachInput();
        HideControlBar();

        if (_presenter is not null)
        {
            _presenter.FramePresented -= OnPresenterFramePresented;
        }

        try
        {
            if (_connection is not null)
            {
                await _connection.DisposeAsync().ConfigureAwait(true);
            }
        }
        catch
        {
            // Cancellation and best-effort shutdown.
        }

        try
        {
            if (_player is not null)
            {
                await _player.DisposeAsync().ConfigureAwait(true);
            }
        }
        catch
        {
            // Best effort.
        }

        try
        {
            if (_source is IAsyncDisposable disposable)
            {
                await disposable.DisposeAsync().ConfigureAwait(true);
            }
        }
        catch
        {
            // Best effort.
        }

        try
        {
            _presenter?.Dispose();
        }
        catch
        {
            // Best effort.
        }

        _cts.Dispose();
        _ = Dispatcher.InvokeAsync(Close);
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

    private void AppendLog(string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {message}";
        _log.Add(line);
        if (_log.Count > 200)
        {
            _log.RemoveRange(0, _log.Count - 200);
        }

        if (_logVisible && !Dispatcher.HasShutdownStarted)
        {
            UpdateLogUi();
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
            // Logging must never break playback.
        }
    }

    private void UpdateLogUi()
    {
        LogText.Text = string.Join(Environment.NewLine, _log);
        if (_logVisible)
        {
            LogScroll.ScrollToEnd();
        }
    }

    private string? BuildControlLine()
    {
        if (_connection?.Control is not { } control)
        {
            return null;
        }

        var state = !_input.IsActive ? "输入未连接" : _input.IsLooking ? "输入·视角" : "输入就绪";
        var line = $"{state} · 待发 {control.PendingMessages}";
        return control.DroppedMessages > 0
            ? $"{line} · 丢 {control.DroppedMessages}"
            : line;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
}
