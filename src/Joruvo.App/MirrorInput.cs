using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Joruvo.App.Interop;
using Joruvo.Core.Protocol;
using Joruvo.Core.Session;
using Joruvo.Input;
using Joruvo.Keymap;

namespace Joruvo.App;

/// <summary>
/// Glue between the WPF mirror window and the scrcpy control channel: pointer/key mapping, fullscreen
/// raw mouse look with cursor capture, and bidirectional clipboard synchronization. Input is only
/// injected while a control channel is attached; everything is executed on the UI thread.
/// </summary>
internal sealed class MirrorInput : IDisposable
{
    private readonly Window _window;
    private readonly Dispatcher _dispatcher;
    private readonly Action<string> _log;
    private readonly Func<CancellationToken, Task<string?>>? _foregroundProbe;
    private readonly DispatcherTimer _flushTimer;
    private readonly DispatcherTimer _ackTimer;

    private InputRouter? _router;
    private ClipboardSynchronizer? _clipboard;
    private IInputSink? _sink;
    private IClipboardSink? _clipboardSink;
    private UhidInjectionSink? _uhidSink;
    private ControlChannel? _channel;
    private RawMouseInput? _rawInput;
    private RawKeyboardInput? _rawKeyboard;
    private IntPtr _windowHandle;
    private Action<DeviceMessage>? _deviceMessageHandler;

    private KeymapRuntime? _keymap;
    private KeymapProfileStore? _keymapStore;
    private ForegroundAppMonitor? _foreground;
    private DispatcherTimer? _keymapTimer;
    private KeymapProfileEntry? _activeKeymapEntry;
    private EffectiveMirrorOptions? _options;
    private string? _keymapDirectory;
    private bool _keymapTimerResolution;
    private bool _lookCaptureActive;
    private bool _directInput;

    // In-place editor live preview: changes are compiled and applied from a working copy, while the
    // file on disk (and the active entry) stay untouched until the editor saves.
    private bool _keymapPreviewActive;
    private CompiledProfile? _keymapPreviewSnapshot;
    private KeymapProfileEntry? _keymapPreviewEntry;

    private int _videoWidth;
    private int _videoHeight;
    private int _displayRotationDegrees;
    private double _surfaceWidthDip;
    private double _surfaceHeightDip;
    private double _dpiX = 1;
    private double _dpiY = 1;

    private bool _clipboardSync;
    private Cursor? _savedCursor;
    private long _lastRecenterMs;
    private int _rawMouseEvents;
    private string? _lastHostClipboard;
    private DispatcherTimer? _clipboardDebounce;
    private bool _disposed;

    public MirrorInput(
        Window window,
        Action<string> log,
        Func<CancellationToken, Task<string?>>? foregroundProbe = null)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _dispatcher = window.Dispatcher;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _foregroundProbe = foregroundProbe;

        _flushTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(8),
        };
        _flushTimer.Tick += (_, _) => Flush();

        _ackTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _ackTimer.Tick += (_, _) => _clipboard?.Tick();
    }

    public bool IsActive => _router is not null && _channel is not null;

    /// <summary>
    /// True when this input layer is attached to the given control channel. A session restart
    /// creates a new channel, so the attachment must not be reused after a settings reconnect.
    /// </summary>
    public bool IsAttachedTo(ControlChannel channel)
    {
        ArgumentNullException.ThrowIfNull(channel);
        return ReferenceEquals(_channel, channel);
    }

    public bool IsLooking => _keymap?.IsLooking ?? false;

    /// <summary>True while the active profile is in its FPS look mode.</summary>
    public bool IsFpsMode => _keymap?.IsFpsMode ?? false;

    /// <summary>
    /// True when the FPS look was entered by a hold FPS binding: the profile ends it when the
    /// trigger is released, while a toggle FPS waits for the trigger to be pressed again.
    /// </summary>
    public bool IsFpsHold => _keymap?.IsFpsHoldMode ?? false;

    /// <summary>
    /// Raw mouse reports and injected look MOVEs since the previous call. Used by the 5 s stats
    /// line so the effective look rate can be compared with the device report rate.
    /// </summary>
    public (int RawMouseEvents, MouseLookIoCounters Look) TakeInputRateSample()
    {
        var raw = _rawMouseEvents;
        _rawMouseEvents = 0;
        var look = _keymap?.TakeLookCounters() ?? default;
        return (raw, look);
    }

    /// <summary>
    /// Keyboard events are captured while a control channel is attached: the keymap consumes them
    /// when a profile is active, otherwise direct input injects them as Android key events.
    /// </summary>
    public bool CapturesKeyboard => IsActive;

    /// <summary>
    /// True when no keymap profile is taking over input. Direct mode injects the native mouse
    /// buttons, wheel and keyboard; keymap mode limits the fallback to left click and wheel.
    /// </summary>
    public bool IsDirectInput => IsActive && !IsKeymapEngaged;

    private bool IsKeymapEngaged => _keymap is { Profile: not null, Options.Enabled: true };

    /// <summary>
    /// True while Raw Input keyboard reports can drive the keymap. The mirror window then skips its
    /// WPF key path to avoid injecting each physical key twice.
    /// </summary>
    public bool RawKeyboardActive => _rawKeyboard is { IsRegistered: true };

    /// <summary>Physical modifier state from raw reports (falls back to WPF when raw is unavailable).</summary>
    public ModifierKeys RawModifiers =>
        _rawKeyboard is { IsRegistered: true } raw ? raw.Modifiers : Keyboard.Modifiers;

    /// <summary>
    /// Extra gate for raw keyboard reports (for example the editor/dialog being open). Raw Input
    /// keeps receiving keys system-wide, so the owner decides when they belong to the mirror.
    /// </summary>
    public Func<bool>? RawKeyboardAllowed { get; set; }

    /// <summary>
    /// Returns true for keys the mirror handles locally (Esc/F1–F3/F11, Alt+H, Ctrl+Shift+E, …).
    /// Those must not also be injected into the keymap.
    /// </summary>
    public Func<Key, bool>? RawKeyFilter { get; set; }

    public bool ClipboardSyncEnabled => _clipboardSync;

    public string? LastDeviceClipboard => _clipboard?.LastDeviceText;

    public event Action<bool>? LookStateChanged;

    /// <summary>Transient keymap message for the mirror window toast (profile switch, hot reload, …).</summary>
    public event Action<string>? KeymapNotice;

    /// <summary>One-line keymap status for the HUD, or null when the HUD line is off or input is not attached.</summary>
    public string? KeymapStatusText
    {
        get
        {
            if (_options?.ShowKeymapHud != true || _sink is null)
            {
                return null;
            }

            if (IsDirectInput)
            {
                return "直控";
            }

            if (_keymap is null)
            {
                return "键位：启动中";
            }

            if (_keymap.StatusText is { } text)
            {
                return text;
            }

            var total = _keymapStore?.Profiles.Count ?? 0;
            if (!string.IsNullOrWhiteSpace(_options.KeymapProfile))
            {
                var name = Path.GetFileName(_options.KeymapProfile);
                // The store only exposes profiles that compile. Distinguish "the file is missing"
                // from "the file exists but failed validation" so a broken JSON is not reported as
                // a missing profile.
                return KeymapProfileFileExists(_options.KeymapProfile)
                    ? $"键位：配置无效 {name}（F2 查看）"
                    : $"键位：未找到 {name}（F3）";
            }

            return total == 0
                ? "键位：无配置（F3）"
                : "键位：未选择（F3）";
        }
    }

    /// <summary>True when a manual profile setting points at an existing file (store or disk).</summary>
    private bool KeymapProfileFileExists(string value)
    {
        if (File.Exists(value))
        {
            return true;
        }

        var name = Path.GetFileName(value);
        foreach (var directory in new[] { _options?.KeymapDirectory, _keymapStore?.Directory, AppPaths.KeymapsDirectory })
        {
            if (!string.IsNullOrWhiteSpace(directory) && File.Exists(Path.Combine(directory, name)))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsKeymapActive => IsKeymapEngaged;

    public string? ActiveKeymapName => _activeKeymapEntry?.DisplayName;

    /// <summary>File of the profile currently applied to the runtime (null when none is selected).</summary>
    public string? ActiveKeymapPath => _activeKeymapEntry?.FilePath;

    /// <summary>The compiled profile the runtime is using (for the editor and the video overlay).</summary>
    public CompiledProfile? CurrentCompiledProfile => _keymap?.Profile;

    /// <summary>Attaches to a freshly connected control channel. The video frame size may still be 0.</summary>
    public void Attach(
        ControlChannel channel,
        HwndSource? source,
        EffectiveMirrorOptions options,
        MirrorSessionProbeResult sessionProbe,
        int videoWidth,
        int videoHeight,
        double surfaceWidthDip,
        double surfaceHeightDip,
        double dpiX,
        double dpiY)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(options);
        Detach();

        _channel = channel;
        var controlSink = new ControlChannelSink(channel);
        _sink = controlSink;
        _clipboardSink = controlSink;

        var injection = TouchInjectionPolicy.Choose(options.TouchInjection, sessionProbe);
        if (injection.Sink == TouchInjectionSink.Uhid)
        {
            try
            {
                var uhid = new UhidInputSink(channel);
                if (uhid.CreateDevice())
                {
                    var wrapper = new UhidInjectionSink(controlSink, uhid);
                    wrapper.SetDisplayRotation(_displayRotationDegrees);
                    _uhidSink = wrapper;
                    _sink = wrapper;
                    _clipboardSink = wrapper;
                }
                else
                {
                    injection = new TouchInjectionChoice(
                        TouchInjectionSink.Sdk,
                        TouchInjectionPolicy.FallbackLog("创建虚拟触摸屏失败"));
                }
            }
            catch (Exception ex)
            {
                injection = new TouchInjectionChoice(
                    TouchInjectionSink.Sdk,
                    TouchInjectionPolicy.FallbackLog("创建虚拟触摸屏失败：" + ex.Message));
            }
        }

        _log(injection.LogMessage);
        _router = new InputRouter(_sink, new InputRouterOptions
        {
            // Direct input (no active keymap profile) gets every native kind. AttachKeymap and
            // UpdateInputMode narrow this to left click + wheel while a profile is engaged.
            NativeFallback = NativeInputKinds.All,
        });
        _directInput = true;
        _clipboard = new ClipboardSynchronizer(_clipboardSink, line => _log("input: " + line));
        _deviceMessageHandler = OnDeviceMessage;
        channel.DeviceMessageReceived += _deviceMessageHandler;

        _windowHandle = source?.Handle ?? IntPtr.Zero;
        if (source is not null)
        {
            try
            {
                _rawInput = new RawMouseInput(source);
                _rawInput.Log = _log;
                _rawInput.MouseMoved += OnRawMouseMoved;
            }
            catch (Exception ex)
            {
                _rawInput = null;
                _log("input: raw mouse unavailable (" + ex.Message + "); keymap look will use window moves");
            }

            try
            {
                _rawKeyboard = new RawKeyboardInput(source);
                _rawKeyboard.KeyChanged += OnRawKeyChanged;
                _log("input: raw keyboard active (IME cannot swallow keymap triggers)");
            }
            catch (Exception ex)
            {
                _rawKeyboard = null;
                _log("input: raw keyboard unavailable (" + ex.Message + "); relying on WPF key events");
            }
        }

        SetVideoSize(videoWidth, videoHeight);
        SetSurface(surfaceWidthDip, surfaceHeightDip, dpiX, dpiY);
        ApplyOptions(options);
        AttachKeymap(options);

        _flushTimer.Start();
        _ackTimer.Start();
        _log("input: control channel attached (direct input / keymap, clipboard sync)");
        _log(
            $"input: look flush is event-driven, at least {MouseLookOptions.TargetFlushIntervalMs} ms apart " +
            $"(<= {1000 / MouseLookOptions.TargetFlushIntervalMs} Hz)");
    }

    /// <summary>Detaches from the session (disconnect, reconnect, window closing).</summary>
    public void Detach()
    {
        _flushTimer.Stop();
        _ackTimer.Stop();
        _clipboardDebounce?.Stop();

        DetachKeymap();

        if (_router is not null)
        {
            _router.ReleaseAll();
        }

        // The virtual device must be destroyed before the control channel goes away. If input had
        // already fallen back, this is a harmless no-op.
        if (_uhidSink is { } uhidSink)
        {
            try
            {
                uhidSink.Device.DestroyDevice();
            }
            catch (Exception ex)
            {
                _log("输入：销毁虚拟触摸屏失败：" + ex.Message);
            }

            _uhidSink = null;
        }

        if (_channel is not null && _deviceMessageHandler is not null)
        {
            _channel.DeviceMessageReceived -= _deviceMessageHandler;
        }

        if (_rawInput is not null)
        {
            _rawInput.MouseMoved -= OnRawMouseMoved;
            _rawInput.Dispose();
            _rawInput = null;
        }

        if (_rawKeyboard is not null)
        {
            _rawKeyboard.KeyChanged -= OnRawKeyChanged;
            _rawKeyboard.Dispose();
            _rawKeyboard = null;
        }

        RestoreCursor();
        _router?.Reset();
        UpdateLookCapture();
        _router = null;
        _clipboard = null;
        _sink = null;
        _clipboardSink = null;
        _channel = null;
        _deviceMessageHandler = null;
        _lastHostClipboard = null;
        _window.ReleaseMouseCapture();
    }

    /// <summary>Applies the settings that do not need a session restart.</summary>
    public void ApplyOptions(EffectiveMirrorOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;

        _clipboardSync = options.ClipboardAutosync;

        if (_clipboard is not null)
        {
            _clipboard.Enabled = options.ClipboardAutosync;
        }

        ApplyKeymapOptions(options);
    }

    private void ApplyKeymapOptions(EffectiveMirrorOptions options)
    {
        if (!options.KeymapEnabled)
        {
            DetachKeymap();
            return;
        }

        if (_keymap is null)
        {
            if (_sink is not null)
            {
                AttachKeymap(options);
            }

            return;
        }

        var directory = options.KeymapDirectory ?? AppPaths.KeymapsDirectory;
        if (!string.Equals(_keymapDirectory, directory, StringComparison.OrdinalIgnoreCase))
        {
            DetachKeymap();
            AttachKeymap(options);
            return;
        }

        // Manual selection has priority: never let foreground polling override it.
        if (!string.IsNullOrWhiteSpace(options.KeymapProfile))
        {
            StopForegroundMonitor();
            var preferred = ResolveKeymapEntry(options.KeymapProfile);
            if (preferred is null)
            {
                _log($"keymap: 配置不可用（不存在或校验失败）\"{options.KeymapProfile}\"");
                if (_activeKeymapEntry is not null)
                {
                    SelectKeymapProfile(null, "manual selection missing");
                }

                KeymapNotice?.Invoke($"键位配置不可用（不存在或校验失败）：{options.KeymapProfile}（F2 查看日志）");
                return;
            }

            if (!ReferenceEquals(preferred.Profile, _activeKeymapEntry?.Profile))
            {
                SelectKeymapProfile(preferred, "manual selection");
            }

            return;
        }

        if (options.KeymapAutoSwitch)
        {
            StartForegroundMonitor();
            return;
        }

        StopForegroundMonitor();
        if (_activeKeymapEntry is not null)
        {
            // The user cleared the manual selection in the settings page.
            SelectKeymapProfile(null, "manual selection cleared");
        }
    }

    /// <summary>Resolves a manual setting: a file name in the store, or an existing JSON path outside it.</summary>
    private KeymapProfileEntry? ResolveKeymapEntry(string? preferred)
    {
        if (string.IsNullOrWhiteSpace(preferred) || _keymapStore is null)
        {
            return null;
        }

        var entry = _keymapStore.FindByName(preferred);
        if (entry is not null)
        {
            return entry;
        }

        if (!File.Exists(preferred))
        {
            return null;
        }

        var result = KeymapLoader.LoadFile(preferred);
        foreach (var issue in result.Issues)
        {
            _log("keymap: " + issue);
        }

        return result.Compiled is null
            ? null
            : new KeymapProfileEntry
            {
                FilePath = result.FilePath,
                Profile = result.Compiled,
                Issues = result.Issues,
            };
    }

    private void AttachKeymap(EffectiveMirrorOptions options)
    {
        if (_keymap is not null || _sink is null || !options.KeymapEnabled)
        {
            return;
        }

        var directory = options.KeymapDirectory ?? AppPaths.KeymapsDirectory;
        if (options.KeymapDirectory is null)
        {
            KeymapDefaults.EnsureSeeded(directory, _log);
        }

        try
        {
            var store = new KeymapProfileStore(directory, LogFromAnyThread);
            store.Changed += OnKeymapStoreChanged;
            store.Reload();
            store.StartWatching();

            var runtime = new KeymapRuntime(
                _sink,
                new KeymapRuntimeOptions
                {
                    Enabled = true,
                },
                _log);
            runtime.LookStateChanged += OnLookStateChanged;
            runtime.CursorPlacementRequested += OnCursorPlacementRequested;
            runtime.StateChanged += OnKeymapStateChanged;
            if (_videoWidth > 0 && _videoHeight > 0)
            {
                runtime.SetFrameSize(_videoWidth, _videoHeight);
            }

            _keymapStore = store;
            _keymap = runtime;
            _keymapDirectory = directory;
            StartKeymapTimer();

            if (!string.IsNullOrWhiteSpace(options.KeymapProfile))
            {
                var entry = ResolveKeymapEntry(options.KeymapProfile);
                if (entry is not null)
                {
                    SelectKeymapProfile(entry, "manual selection");
                }
                else
                {
                    _log($"keymap: 找不到启动配置 \"{options.KeymapProfile}\"");
                    KeymapNotice?.Invoke($"找不到键位配置：{options.KeymapProfile}");
                }
            }
            else if (options.KeymapAutoSwitch)
            {
                StartForegroundMonitor();
                var entry = store.SelectForPackage(_foreground?.CurrentPackage);
                if (entry is not null)
                {
                    SelectKeymapProfile(entry, "auto: initial");
                }
            }
            else
            {
                _log($"keymap: {store.Profiles.Count} 个配置可用，但尚未选择；当前为直控模式");
                KeymapNotice?.Invoke("键位已启用：未选择配置时为直控（F3 → 键位映射选择配置）");
            }

            UpdateInputMode(force: true);
        }
        catch (Exception ex)
        {
            _log("keymap: attach failed — " + ex);
            DetachKeymap();
        }
    }

    private void DetachKeymap()
    {
        _keymapTimer?.Stop();
        _keymapTimer = null;
        StopForegroundMonitor();

        if (_keymap is not null)
        {
            _keymap.LookStateChanged -= OnLookStateChanged;
            _keymap.CursorPlacementRequested -= OnCursorPlacementRequested;
            _keymap.StateChanged -= OnKeymapStateChanged;
            _keymap.Dispose();
            _keymap = null;
        }

        if (_keymapStore is not null)
        {
            _keymapStore.Changed -= OnKeymapStoreChanged;
            _keymapStore.Dispose();
            _keymapStore = null;
        }

        if (_keymapTimerResolution)
        {
            timeEndPeriod(1);
            _keymapTimerResolution = false;
        }

        _activeKeymapEntry = null;
        _keymapDirectory = null;
        _keymapPreviewActive = false;
        _keymapPreviewSnapshot = null;
        _keymapPreviewEntry = null;
        UpdateLookCapture();
        UpdateInputMode();
    }

    private void OnKeymapStateChanged() => UpdateInputMode();

    /// <summary>
    /// Applies the mode-dependent native fallback. Direct mode gets right/middle/side buttons,
    /// wheel and keyboard; an engaged keymap keeps only the left button and wheel so unmapped
    /// input cannot bypass the profile.
    /// </summary>
    private void UpdateInputMode(bool force = false)
    {
        if (_router is null)
        {
            return;
        }

        var direct = IsDirectInput;
        var changed = direct != _directInput;
        if (!force && !changed)
        {
            return;
        }

        _directInput = direct;
        _router.Options.NativeFallback = direct
            ? NativeInputKinds.All
            : NativeInputKinds.LeftButtonAndWheel;

        // A mode switch must not leave a held key or pointer injected into the new mode.
        _router.ReleaseAll();
        _rawKeyboard?.Reset();
        if (changed)
        {
            _log($"input: {(direct ? "direct" : "keymap")} mode");
        }
    }

    private void StartKeymapTimer()
    {
        if (_keymapTimer is not null)
        {
            return;
        }

        _keymapTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(KeymapRuntime.TickIntervalMs),
        };
        _keymapTimer.Tick += (_, _) => _keymap?.Tick();
        _keymapTimer.Start();

        if (!_keymapTimerResolution)
        {
            timeBeginPeriod(1);
            _keymapTimerResolution = true;
        }
    }

    private void StartForegroundMonitor()
    {
        if (_foreground is not null || _foregroundProbe is null || _keymapStore is null ||
            _keymapStore.Profiles.Count == 0)
        {
            return;
        }

        _foreground = new ForegroundAppMonitor(_foregroundProbe, TimeSpan.FromSeconds(2), LogFromAnyThread);
        _foreground.PackageChanged += OnForegroundPackageChanged;
        _foreground.Start();
    }

    private void StopForegroundMonitor()
    {
        if (_foreground is null)
        {
            return;
        }

        _foreground.PackageChanged -= OnForegroundPackageChanged;
        _foreground.Dispose();
        _foreground = null;
    }

    private void OnForegroundPackageChanged(string? package)
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        _dispatcher.BeginInvoke(new Action(() => ApplyForegroundPackage(package)));
    }

    /// <summary>Logs that may originate from the file watcher or the foreground poller.</summary>
    private void LogFromAnyThread(string message)
    {
        if (_dispatcher.CheckAccess())
        {
            _log(message);
            return;
        }

        if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _log(message)));
        }
    }

    private void ApplyForegroundPackage(string? package)
    {
        if (_keymapPreviewActive)
        {
            // The in-place editor owns the runtime profile until it saves or is closed.
            return;
        }

        if (!string.IsNullOrWhiteSpace(_options?.KeymapProfile))
        {
            // Manual selection never yields to the foreground app.
            return;
        }

        if (_options is not { KeymapAutoSwitch: true } || _keymapStore is null || _keymap is null)
        {
            return;
        }

        var entry = _keymapStore.SelectForPackage(package);
        if (entry is null)
        {
            if (_activeKeymapEntry is not null)
            {
                SelectKeymapProfile(null, "auto: " + (package ?? "unknown"));
            }

            return;
        }

        if (string.Equals(entry.FilePath, _activeKeymapEntry?.FilePath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _log($"keymap: foreground {package ?? "unknown"} -> \"{entry.DisplayName}\"");
        SelectKeymapProfile(entry, "auto: " + (package ?? "unknown"));
    }

    private void OnKeymapStoreChanged()
    {
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        _dispatcher.BeginInvoke(new Action(OnKeymapReloaded));
    }

    private void OnKeymapReloaded()
    {
        if (_keymapStore is null || _keymap is null)
        {
            return;
        }

        if (_keymapPreviewActive)
        {
            // The editor works on a copy and already applied the latest valid preview; a file
            // watcher event (for example from an external tool) must not replace it.
            _log("keymap: reload ignored while editor preview is active");
            return;
        }

        var errors = _keymapStore.Issues.Where(issue => issue.Severity == KeymapIssueSeverity.Error).ToList();
        foreach (var issue in errors)
        {
            _log("keymap: " + issue);
        }

        var manual = _options?.KeymapProfile;
        if (!string.IsNullOrWhiteSpace(manual))
        {
            var entry = ResolveKeymapEntry(manual);
            if (entry is null)
            {
                _log($"keymap: 配置 \"{manual}\" 在热加载后不可用（不存在或校验失败）");
                KeymapNotice?.Invoke($"键位配置不可用（不存在或校验失败）：{manual}（F2 查看日志）");
                if (_activeKeymapEntry is not null && !File.Exists(_activeKeymapEntry.FilePath))
                {
                    SelectKeymapProfile(null, "manual profile removed");
                }

                return;
            }

            if (!ReferenceEquals(entry.Profile, _activeKeymapEntry?.Profile))
            {
                SelectKeymapProfile(entry, "hot reload");
            }

            KeymapNotice?.Invoke(errors.Count > 0
                ? $"键位配置有 {errors.Count} 个错误，继续使用上一次成功版本（F2 查看日志）"
                : "键位配置已热加载");
            return;
        }

        if (_options?.KeymapAutoSwitch == true)
        {
            if (_keymapStore.Profiles.Count > 0)
            {
                StartForegroundMonitor();
            }
            else
            {
                StopForegroundMonitor();
            }

            var current = _activeKeymapEntry;
            var entry = current is null ? null : _keymapStore.FindByName(current.FileName);
            entry ??= _keymapStore.SelectForPackage(_foreground?.CurrentPackage);
            if (entry is not null &&
                (current is null || !string.Equals(entry.FilePath, current.FilePath, StringComparison.OrdinalIgnoreCase) ||
                 !ReferenceEquals(entry.Profile, current.Profile)))
            {
                SelectKeymapProfile(entry, "hot reload");
            }
            else if (entry is null && current is not null)
            {
                SelectKeymapProfile(null, "profile removed");
            }

            KeymapNotice?.Invoke(errors.Count > 0
                ? $"键位配置有 {errors.Count} 个错误，继续使用上一次成功版本（F2 查看日志）"
                : "键位配置已热加载");
        }
    }

    private void SelectKeymapProfile(KeymapProfileEntry? entry, string reason)
    {
        if (_keymap is null)
        {
            return;
        }

        if (entry is null)
        {
            if (_activeKeymapEntry is not null)
            {
                _keymap.SetProfile(null);
                _activeKeymapEntry = null;
                _log("keymap: no profile selected; direct input active");
                KeymapNotice?.Invoke("键位：未加载配置，已切换为直控");
            }

            return;
        }

        if (ReferenceEquals(entry.Profile, _activeKeymapEntry?.Profile))
        {
            return;
        }

        _keymap.SetProfile(entry.Profile);
        _activeKeymapEntry = entry;
        _log($"keymap: active \"{entry.DisplayName}\" ({reason})");
        KeymapNotice?.Invoke($"键位：{entry.DisplayName}");
    }

    /// <summary>
    /// Loads and applies one profile immediately (editor "试运行"). Invalid files are rejected and
    /// the current profile keeps running.
    /// </summary>
    public KeymapApplyOutcome ApplyKeymapFile(string path)
    {
        if (_sink is null)
        {
            return new KeymapApplyOutcome(
                false,
                [new KeymapIssue(KeymapIssueSeverity.Error, path, string.Empty, "控制通道尚未连接；保存后下次投屏生效。")]);
        }

        if (_keymap is null)
        {
            return new KeymapApplyOutcome(
                false,
                [new KeymapIssue(KeymapIssueSeverity.Error, path, string.Empty,
                    "当前投屏未启用键位映射；请先在 F3 → 键位映射中启用并选择配置。")]);
        }

        var result = KeymapLoader.LoadFile(path);
        if (!result.IsValid || result.Compiled is null)
        {
            return new KeymapApplyOutcome(false, result.Issues);
        }

        var entry = new KeymapProfileEntry
        {
            FilePath = result.FilePath,
            Profile = result.Compiled,
            Issues = result.Issues,
        };
        if (_options is not null)
        {
            // Keep hot reload/manual selection pointed at the edited file.
            _options = _options with { KeymapProfile = result.FilePath };
        }

        SelectKeymapProfile(entry, "editor apply");
        return new KeymapApplyOutcome(true, result.Issues);
    }

    /// <summary>
    /// Starts an in-place edit session. The applied profile is snapshotted so discarding the working
    /// copy (or leaving without saving) can restore exactly what was running before.
    /// </summary>
    public void BeginKeymapPreview()
    {
        if (_keymapPreviewActive)
        {
            return;
        }

        _keymapPreviewSnapshot = _keymap?.Profile;
        _keymapPreviewEntry = _activeKeymapEntry;
        _keymapPreviewActive = true;
        _log("keymap edit: preview session started (working copy; file untouched)");
    }

    /// <summary>
    /// Compiles the editor's working copy and applies it live without touching the profile file or
    /// the remembered manual selection. Invalid intermediate edits are rejected; the last valid
    /// preview stays active until the next successful update or restore.
    /// </summary>
    public KeymapApplyOutcome PreviewKeymapProfile(KeymapProfile profile, string source)
    {
        if (_sink is null || _keymap is null)
        {
            return new KeymapApplyOutcome(
                false,
                [new KeymapIssue(KeymapIssueSeverity.Error, source, string.Empty,
                    "当前投屏未启用键位映射；预览仅在编辑器中生效。")]);
        }

        if (!_keymapPreviewActive)
        {
            BeginKeymapPreview();
        }

        string json;
        try
        {
            json = KeymapWriter.Serialize(profile);
        }
        catch (Exception ex)
        {
            return new KeymapApplyOutcome(
                false,
                [new KeymapIssue(KeymapIssueSeverity.Error, source, string.Empty, "无法序列化工作副本：" + ex.Message)]);
        }

        var result = KeymapLoader.LoadJson(json, source);
        if (!result.IsValid || result.Compiled is null)
        {
            return new KeymapApplyOutcome(false, result.Issues);
        }

        // Keep _activeKeymapEntry and _options.KeymapProfile unchanged: the file on disk is still the
        // original until the editor's Save writes the working copy back.
        _keymap.SetProfile(result.Compiled, log: false);
        return new KeymapApplyOutcome(true, result.Issues);
    }

    /// <summary>
    /// Called after the working copy was written to disk and applied. The saved profile becomes the
    /// new restore point for the rest of the edit session (further edits preview on top of it).
    /// </summary>
    public void CommitKeymapPreview()
    {
        if (!_keymapPreviewActive)
        {
            return;
        }

        _keymapPreviewSnapshot = _keymap?.Profile;
        _keymapPreviewEntry = _activeKeymapEntry;
        _log("keymap edit: preview committed to " + (_activeKeymapEntry?.FilePath ?? "<memory>"));
    }

    /// <summary>Ends the edit session; unless committed, restores the profile from before editing.</summary>
    public void CancelKeymapPreview()
    {
        if (!_keymapPreviewActive)
        {
            return;
        }

        _keymapPreviewActive = false;
        var snapshot = _keymapPreviewSnapshot;
        var entry = _keymapPreviewEntry;
        _keymapPreviewSnapshot = null;
        _keymapPreviewEntry = null;

        if (_keymap is not null)
        {
            _keymap.SetProfile(snapshot, log: false);
        }

        _activeKeymapEntry = entry;
        _log("keymap edit: preview ended; " + (snapshot is null ? "no profile restored" : "previous profile restored"));
    }

    public void SetVideoSize(int width, int height)
    {
        _videoWidth = Math.Max(0, width);
        _videoHeight = Math.Max(0, height);
        if (_videoWidth > 0 && _videoHeight > 0)
        {
            _router?.SetFrameSize(_videoWidth, _videoHeight);
            _keymap?.SetFrameSize(_videoWidth, _videoHeight);
        }
    }

    public void SetSurface(double widthDip, double heightDip, double dpiX, double dpiY)
    {
        _surfaceWidthDip = Math.Max(0, widthDip);
        _surfaceHeightDip = Math.Max(0, heightDip);
        _dpiX = dpiX > 0 ? dpiX : 1;
        _dpiY = dpiY > 0 ? dpiY : 1;
    }

    /// <summary>True while touch events are really going through the UHID device.</summary>
    public bool IsUhidInjectionActive => _uhidSink is { UsesUhid: true };

    /// <summary>
    /// Passes the current display rotation (0, 90, 180 or 270 degrees) to the virtual touch screen.
    /// The value is kept while SDK injection is active and applied when a later UHID device is made.
    /// </summary>
    public void SetDisplayRotation(int degrees)
    {
        if (degrees is not (0 or 90 or 180 or 270))
        {
            _log("输入：忽略无效的显示旋转 " + degrees);
            return;
        }

        _displayRotationDegrees = degrees;
        _uhidSink?.SetDisplayRotation(degrees);
    }

    /// <summary>
    /// Switches touch injection from the virtual device to the regular scrcpy control path without
    /// recreating the input stack. Used when the device never showed up after UHID_CREATE.
    /// Keyboard, mouse buttons, wheel and clipboard always stay on the regular channel.
    /// </summary>
    public bool FallbackToSdkInjection(string reason)
    {
        if (_uhidSink is not { UsesUhid: true } uhidSink)
        {
            return false;
        }

        // Lift every pointer through the old path before switching; otherwise the router and the
        // device would disagree about which touches are still held.
        _keymap?.ReleaseAll();
        _router?.ReleaseAll();
        try
        {
            uhidSink.Device.ReleaseAll();
            uhidSink.Device.DestroyDevice();
        }
        catch (Exception ex)
        {
            _log("输入：销毁虚拟触摸屏失败：" + ex.Message);
        }

        uhidSink.FallbackToSdk();
        _log(TouchInjectionPolicy.FallbackLog(reason));
        return true;
    }

    public bool MouseDown(PointerButton button, Point point)
    {
        if (!TryMap(point, out var x, out var y, out var inside))
        {
            return false;
        }

        if (!inside)
        {
            // Clicks in the letterbox bars must not reach the device (including BACK/HOME).
            return false;
        }

        if (_keymap is not null)
        {
            _keymap.SetModifiers(CurrentModifiers());
            if (_keymap.MouseDown(button, x, y))
            {
                _window.CaptureMouse();
                return true;
            }
        }

        if (_router!.Down(button, x, y))
        {
            _window.CaptureMouse();
            return true;
        }

        return false;
    }

    public bool MouseMove(Point point)
    {
        if (!TryMap(point, out var x, out var y, out _))
        {
            return false;
        }

        if (_keymap is not null)
        {
            _keymap.SetModifiers(CurrentModifiers());
            if (_keymap.MouseMove(x, y))
            {
                return true;
            }
        }

        return _router!.Move(x, y);
    }

    public bool MouseUp(PointerButton button, Point point)
    {
        if (!TryMap(point, out var x, out var y, out _))
        {
            // The video size became unknown (rotation/reconnect): never leave a pointer down.
            _keymap?.ReleaseAll();
            _router?.ReleaseAll();
            _window.ReleaseMouseCapture();
            return false;
        }

        if (_keymap is not null)
        {
            _keymap.SetModifiers(CurrentModifiers());
            if (_keymap.MouseUp(button, x, y))
            {
                if (!_router!.IsLeftDown && !IsLooking)
                {
                    _window.ReleaseMouseCapture();
                }

                return true;
            }
        }

        var handled = _router!.Up(button, x, y);
        if (!_router.IsLeftDown && !IsLooking)
        {
            _window.ReleaseMouseCapture();
        }

        return handled;
    }

    public bool Wheel(int delta, Point point)
    {
        if (delta == 0 || !TryMap(point, out var x, out var y, out _))
        {
            return false;
        }

        return _router!.Wheel(delta / 120.0, x, y);
    }

    public bool KeyDown(Key key)
    {
        if (_router is null)
        {
            return false;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (_keymap is not null)
        {
            var modifiers = CurrentModifiers();
            _keymap.SetModifiers(modifiers);
            if (_keymap.KeyDown(virtualKey, modifiers))
            {
                return true;
            }
        }

        return _router.KeyDown(virtualKey, CurrentMetaState());
    }

    public bool KeyUp(Key key)
    {
        if (_router is null)
        {
            return false;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (_keymap is not null)
        {
            var modifiers = CurrentModifiers();
            _keymap.SetModifiers(modifiers);
            if (_keymap.KeyUp(virtualKey, modifiers))
            {
                return true;
            }
        }

        return _router.KeyUp(virtualKey, CurrentMetaState());
    }

    /// <summary>Releases all injected pointers/keys (focus loss, overlay, disconnect).</summary>
    public void ReleaseAll()
    {
        _keymap?.ReleaseAll();
        _router?.ReleaseAll();
        _uhidSink?.ReleaseAll();
        _rawKeyboard?.Reset();
        _window.ReleaseMouseCapture();
    }

    public void Flush()
    {
        _keymap?.Flush();
        _router?.Flush();

        if (IsLooking && _windowHandle != IntPtr.Zero)
        {
            var now = Environment.TickCount64;
            if (now - _lastRecenterMs >= 250)
            {
                _lastRecenterMs = now;
                RawMouseInput.Recenter(_windowHandle);
            }
        }
    }

    /// <summary>Sends the host clipboard to the device so the next Ctrl+V (or our paste) works.</summary>
    public bool SendHostClipboard(bool paste)
    {
        if (_clipboard is null)
        {
            return false;
        }

        var text = ReadHostClipboard();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        _lastHostClipboard = text;
        return _clipboard.SendFromHost(text, paste, force: true);
    }

    /// <summary>Explicit "send text" from the UI; always sends, even when it equals the last clipboard.</summary>
    public bool SendText(string text, bool paste = true)
    {
        if (_clipboard is null || string.IsNullOrEmpty(text))
        {
            return false;
        }

        return _clipboard.SendFromHost(text, paste, force: true);
    }

    public void Command(ControlMessageType command) => _router?.KeyCommand(command);

    public void Tap(int androidKeyCode) => _router?.Tap(androidKeyCode);

    public void Back() => _router?.Back();

    public void SetDisplayPower(bool on) => _sink?.SetDisplayPower(on);

    /// <summary>Called for WM_CLIPBOARDUPDATE; debounced because one copy triggers several updates.</summary>
    public void OnHostClipboardChanged()
    {
        if (!ClipboardSyncEnabled || _clipboard is null || _disposed)
        {
            return;
        }

        _clipboardDebounce ??= CreateClipboardDebounce();
        _clipboardDebounce.Stop();
        _clipboardDebounce.Start();
    }

    private DispatcherTimer CreateClipboardDebounce()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(120),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!ClipboardSyncEnabled || _clipboard is null)
            {
                return;
            }

            var text = ReadHostClipboard();
            if (string.IsNullOrEmpty(text) || string.Equals(text, _lastHostClipboard, StringComparison.Ordinal))
            {
                return;
            }

            _lastHostClipboard = text;
            if (_clipboard.SendFromHost(text))
            {
                _log("clipboard: host -> device");
            }
        };
        return timer;
    }

    private void OnDeviceMessage(DeviceMessage message)
    {
        // Reader thread; the clipboard and the rest of the input state live on the UI thread.
        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        _dispatcher.BeginInvoke(new Action(() => HandleDeviceMessage(message)));
    }

    private void HandleDeviceMessage(DeviceMessage message)
    {
        if (_clipboard is null || !ClipboardSyncEnabled)
        {
            return;
        }

        switch (message)
        {
            case ClipboardMessage clipboard when _clipboard.ReceiveFromDevice(clipboard.Text):
                ApplyHostClipboard(clipboard.Text);
                _log("clipboard: device -> host");
                break;
            case ClipboardAckMessage ack:
                _clipboard.Acknowledge(ack.Sequence);
                break;
        }
    }

    private void ApplyHostClipboard(string text)
    {
        _lastHostClipboard = text;
        if (TrySetHostClipboard(text))
        {
            return;
        }

        var attempts = 0;
        var retry = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(80),
        };
        retry.Tick += (_, _) =>
        {
            if (TrySetHostClipboard(text))
            {
                retry.Stop();
                return;
            }

            if (++attempts >= 3)
            {
                retry.Stop();
                _log("clipboard: could not update the host clipboard (locked by another application)");
            }
        };
        retry.Start();
    }

    private static bool TrySetHostClipboard(string text)
    {
        try
        {
            if (Clipboard.ContainsText() && string.Equals(Clipboard.GetText(), text, StringComparison.Ordinal))
            {
                return true;
            }

            Clipboard.SetText(text);
            return true;
        }
        catch (Exception)
        {
            // CLIPBRD_E_CANT_OPEN when another process holds the clipboard; retried by the caller.
            return false;
        }
    }

    private static string? ReadHostClipboard()
    {
        try
        {
            return Clipboard.ContainsText() ? Clipboard.GetText() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private bool TryMap(Point point, out int x, out int y, out bool inside)
    {
        x = 0;
        y = 0;
        inside = false;
        if (_router is null || _videoWidth <= 0 || _videoHeight <= 0 ||
            _surfaceWidthDip <= 0 || _surfaceHeightDip <= 0)
        {
            return false;
        }

        var result = PointerMapper.Map(
            point.X * _dpiX,
            point.Y * _dpiY,
            _videoWidth,
            _videoHeight,
            _surfaceWidthDip * _dpiX,
            _surfaceHeightDip * _dpiY);
        x = result.X;
        y = result.Y;
        inside = result.Inside;
        return true;
    }

    private void OnRawMouseMoved(int deltaX, int deltaY)
    {
        _rawMouseEvents++;
        _keymap?.AddLookDelta(deltaX, deltaY);
    }

    /// <summary>
    /// Feeds one physical key report from <see cref="RawKeyboardInput"/>. The gate/filter keep
    /// dialogs, local shortcuts and unfocused windows out; WPF skips the keymap when raw is active.
    /// </summary>
    private void OnRawKeyChanged(Key key, bool isDown)
    {
        if (!CapturesKeyboard || !_window.IsActive)
        {
            return;
        }

        if (RawKeyboardAllowed?.Invoke() == false)
        {
            return;
        }

        if (RawKeyFilter?.Invoke(key) == true)
        {
            return;
        }

        if (!IsKeyboardFocusOnMirror())
        {
            return;
        }

        if (isDown)
        {
            KeyDown(key);
        }
        else
        {
            KeyUp(key);
        }
    }

    /// <summary>True when WPF keyboard focus is on the mirror window, not a dialog/popup/menu.</summary>
    private bool IsKeyboardFocusOnMirror()
    {
        if (Keyboard.FocusedElement is not DependencyObject focused)
        {
            return true;
        }

        return ReferenceEquals(focused, _window) || _window.IsAncestorOf(focused);
    }

    private void OnLookStateChanged(bool active) => UpdateLookCapture();

    /// <summary>Moves the host cursor after a FPS-exit button (backpack/map) asked for a position.</summary>
    private void OnCursorPlacementRequested(KeymapPoint point)
    {
        if (_windowHandle == IntPtr.Zero || _videoWidth <= 0 || _videoHeight <= 0 ||
            _surfaceWidthDip <= 0 || _surfaceHeightDip <= 0)
        {
            return;
        }

        var scale = Math.Min(_surfaceWidthDip / _videoWidth, _surfaceHeightDip / _videoHeight);
        if (scale <= 0)
        {
            return;
        }

        var shownWidth = _videoWidth * scale;
        var shownHeight = _videoHeight * scale;
        var left = (_surfaceWidthDip - shownWidth) / 2;
        var top = (_surfaceHeightDip - shownHeight) / 2;
        var clientX = left + Math.Clamp(point.X, 0, 1) * shownWidth;
        var clientY = top + Math.Clamp(point.Y, 0, 1) * shownHeight;
        RawMouseInput.MoveCursorToClient(
            _windowHandle,
            (int)Math.Round(clientX * _dpiX),
            (int)Math.Round(clientY * _dpiY));
    }

    /// <summary>Hides, clips and recenters the cursor while any keymap look action is active.</summary>
    private void UpdateLookCapture()
    {
        var active = IsLooking;
        if (active == _lookCaptureActive)
        {
            return;
        }

        _lookCaptureActive = active;
        if (active)
        {
            timeBeginPeriod(1);
            if (_windowHandle != IntPtr.Zero)
            {
                _savedCursor = _window.Cursor;
                _window.Cursor = Cursors.None;
                RawMouseInput.ClipToClient(_windowHandle);
                RawMouseInput.Recenter(_windowHandle);
                _lastRecenterMs = Environment.TickCount64;
            }
        }
        else
        {
            timeEndPeriod(1);
            RestoreCursor();
        }

        LookStateChanged?.Invoke(active);
    }

    private void RestoreCursor()
    {
        RawMouseInput.ReleaseClip();
        _window.Cursor = _savedCursor;
        _savedCursor = null;
    }

    /// <summary>
    /// Physical modifier state. Raw Input is authoritative while registered because the active IME
    /// can hide modifier transitions from WPF (for example Shift used as the joystick BoostKey).
    /// </summary>
    private ModifierKeys CurrentKeyboardModifiers =>
        _rawKeyboard is { IsRegistered: true } raw ? raw.Modifiers : Keyboard.Modifiers;

    private KeymapModifiers CurrentModifiers()
    {
        var modifiers = CurrentKeyboardModifiers;
        var result = KeymapModifiers.None;
        if ((modifiers & ModifierKeys.Shift) != 0)
        {
            result |= KeymapModifiers.Shift;
        }

        if ((modifiers & ModifierKeys.Control) != 0)
        {
            result |= KeymapModifiers.Control;
        }

        if ((modifiers & ModifierKeys.Alt) != 0)
        {
            result |= KeymapModifiers.Alt;
        }

        if ((modifiers & ModifierKeys.Windows) != 0)
        {
            result |= KeymapModifiers.Windows;
        }

        return result;
    }

    private MetaState CurrentMetaState()
    {
        var modifiers = CurrentKeyboardModifiers;
        return AndroidKeyMap.MetaFromModifiers(
            shift: (modifiers & ModifierKeys.Shift) != 0,
            control: (modifiers & ModifierKeys.Control) != 0,
            alt: (modifiers & ModifierKeys.Alt) != 0,
            windows: (modifiers & ModifierKeys.Windows) != 0);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Detach();
    }

    /// <summary>
    /// Wraps both touch paths so a post-create confirmation can switch to the regular control
    /// channel in place. The router and keymap runtime keep their sink reference; non-touch input
    /// always goes to the original control channel.
    /// </summary>
    private sealed class UhidInjectionSink : IInputSink, IClipboardSink
    {
        private readonly IInputSink _sdk;
        private readonly IClipboardSink _sdkClipboard;
        private readonly UhidInputSink _uhid;
        private IInputSink _touch;

        public UhidInjectionSink(ControlChannelSink sdk, UhidInputSink uhid)
        {
            _sdk = sdk ?? throw new ArgumentNullException(nameof(sdk));
            _sdkClipboard = sdk;
            _uhid = uhid ?? throw new ArgumentNullException(nameof(uhid));
            _touch = uhid;
        }

        public bool UsesUhid { get; private set; } = true;

        public UhidInputSink Device => _uhid;

        public void FallbackToSdk()
        {
            _touch = _sdk;
            UsesUhid = false;
        }

        public bool ReleaseAll() => _uhid.ReleaseAll();

        public void SetDisplayRotation(int degrees) => _uhid.SetDisplayRotation(degrees);

        public void Touch(
            MotionAction action,
            long pointerId,
            int x,
            int y,
            int frameWidth,
            int frameHeight,
            MotionButton buttons,
            MotionButton actionButton,
            bool droppable)
        {
            _touch.Touch(action, pointerId, x, y, frameWidth, frameHeight, buttons, actionButton, droppable);
        }

        public void Key(KeyEventAction action, int androidKeyCode, uint repeat, MetaState metaState) =>
            _sdk.Key(action, androidKeyCode, repeat, metaState);

        public void Scroll(int x, int y, int frameWidth, int frameHeight, float horizontal, float vertical) =>
            _sdk.Scroll(x, y, frameWidth, frameHeight, horizontal, vertical);

        public void Back(KeyEventAction action) => _sdk.Back(action);

        public void GetClipboard(CopyKey copyKey) => _sdk.GetClipboard(copyKey);

        public void Command(ControlMessageType command) => _sdk.Command(command);

        public void SetDisplayPower(bool on) => _sdk.SetDisplayPower(on);

        public void SetClipboard(ulong sequence, bool paste, string text) =>
            _sdkClipboard.SetClipboard(sequence, paste, text);
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint timeEndPeriod(uint period);
}

/// <summary>Touch path selected for one session.</summary>
internal enum TouchInjectionSink
{
    Sdk,
    Uhid,
}

/// <summary>Selected touch path plus the user-visible log line explaining it.</summary>
internal readonly record struct TouchInjectionChoice(TouchInjectionSink Sink, string LogMessage);

/// <summary>Pure selection/fallback policy, testable without a window or a device.</summary>
internal static class TouchInjectionPolicy
{
    public const string FallbackMessage = "输入：虚拟触摸屏不可用，已回退到 SDK 注入";

    public static bool IsUhidRequested(string? configured) =>
        string.Equals(configured, "uhid", StringComparison.OrdinalIgnoreCase);

    public static TouchInjectionChoice Choose(string? configured, MirrorSessionProbeResult probe)
    {
        if (!IsUhidRequested(configured))
        {
            return new TouchInjectionChoice(TouchInjectionSink.Sdk, "输入：触摸注入 = SDK 注入");
        }

        return probe.IsUhidAvailable
            ? new TouchInjectionChoice(TouchInjectionSink.Uhid, "输入：触摸注入 = 虚拟触摸屏（UHID）")
            : new TouchInjectionChoice(TouchInjectionSink.Sdk, FallbackLog(probe.DescribeUhidStatus()));
    }

    public static string FallbackLog(string detail) =>
        FallbackMessage +
        "（" + detail + "）。可在 设置 → 控制与输入 改用“SDK 注入”，" +
        "或换用支持 Android 8.1+ 且可打开 /dev/uhid 的设备。";
}
