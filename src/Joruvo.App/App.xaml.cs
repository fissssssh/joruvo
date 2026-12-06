using System.IO;
using System.Windows;
using System.Windows.Threading;
using Joruvo.Core.Adb;
using Joruvo.Core.Dependencies;

namespace Joruvo.App;

public partial class App : Application
{
    private const string NoDependencyDownloadVariable = "JORUVO_NO_DEP_DOWNLOAD";

    private static readonly string LogPath = AppPaths.DefaultLogFile;

    private DeviceManagerWindow? _manager;
    private MainWindow? _mirror;
    private SettingsWindow? _settingsWindow;
    private bool _quitting;
    private bool _switchToManager;

    public AppOptions Options { get; private set; } = new();

    public AppSettings Settings { get; private set; } = new();

    public string EffectiveAdbPath { get; private set; } = "adb";

    /// <summary>Downloads missing adb/FFmpeg/scrcpy-server into the per-user dependency folder.</summary>
    public DependencyManager Dependencies { get; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        Options = AppOptions.Parse();
        Settings = AppSettings.Load();

        // Never let a failed download prevent the app from opening: the regular error cards remain
        // available and the user can retry from the device manager.
        try
        {
            PrepareDependenciesAtStartup();
        }
        catch (Exception ex)
        {
            WriteLog("dependency bootstrap failed: " + ex);
        }

        RefreshEffectiveAdbPath();

        try
        {
            if (Options.IsDirectMirror)
            {
                OpenMirror(Options.Serial, null);
            }
            else
            {
                ShowManager();
            }
        }
        catch (Exception ex)
        {
            WriteLog("startup failed: " + ex);
            MessageBox.Show(
                "Joruvo 启动失败：\n" + ex.Message,
                "Joruvo",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dependencies.Dispose();
        base.OnExit(e);
    }

    /// <summary>
    /// Detects missing runtime assets and offers/executes the portable download. Called before the
    /// first window so adb and FFmpeg are ready by the time a session starts.
    /// </summary>
    private void PrepareDependenciesAtStartup()
    {
        var statuses = Dependencies.CheckAll();
        WriteLog("dependencies: " + DescribeDependencies(statuses));

        if (!AutoDownloadDependencies)
        {
            WriteLog("dependency auto-download disabled");
            return;
        }

        var missing = statuses.Where(status => !status.Present).Select(status => status.Kind).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        WriteLog("dependencies missing: " + string.Join(", ", missing.Select(DependencyKinds.Id)));
        ShowDependencySetup(owner: null, autoStart: true, kinds: missing);
    }

    private bool AutoDownloadDependencies =>
        !Options.NoDependencyDownload && !IsEnvironmentFlagEnabled(NoDependencyDownloadVariable);

    /// <summary>Opens the dependency setup dialog and refreshes the effective adb path afterwards.</summary>
    public bool ShowDependencySetup(
        Window? owner = null,
        bool autoStart = false,
        IReadOnlyList<DependencyKind>? kinds = null)
    {
        var window = new DependencySetupWindow(this, kinds ?? DependencyKinds.All, autoStart);
        if (owner is not null)
        {
            window.Owner = owner;
        }

        window.ShowDialog();
        RefreshEffectiveAdbPath();
        WriteLog($"dependency setup: {(window.AllReady ? "ready" : "incomplete")}");
        return window.AllReady;
    }

    /// <summary>Prefers a usable explicit/saved adb path, then the normal locator (bundled/managed/PATH).</summary>
    private void RefreshEffectiveAdbPath()
    {
        var explicitPath = Options.AdbPath;
        if (!string.IsNullOrWhiteSpace(explicitPath) && AdbLocator.Exists(explicitPath))
        {
            EffectiveAdbPath = explicitPath;
            return;
        }

        var saved = Settings.AdbPath;
        if (!string.IsNullOrWhiteSpace(saved) && AdbLocator.Exists(saved))
        {
            EffectiveAdbPath = saved;
            return;
        }

        EffectiveAdbPath = AdbLocator.Find();
    }

    private static string DescribeDependencies(IEnumerable<DependencyStatus> statuses)
    {
        return string.Join(
            ", ",
            statuses.Select(status => status.Present
                ? $"{status.Id}={status.Path}"
                : $"{status.Id}=missing"));
    }

    private static bool IsEnvironmentFlagEnabled(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return value is not null &&
               (value.Equals("1", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                value.Equals("yes", StringComparison.OrdinalIgnoreCase));
    }

    public void ShowManager()
    {
        if (_manager is null)
        {
            _manager = new DeviceManagerWindow(Settings, EffectiveAdbPath);
            _manager.Closed += OnManagerClosed;
        }

        _manager.Show();
        if (_manager.WindowState == WindowState.Minimized)
        {
            _manager.WindowState = WindowState.Normal;
        }

        _manager.Activate();
        _manager.RefreshOnShow();
    }

    public void OpenMirror(string? serial, string? deviceLabel)
    {
        if (_mirror is { IsLoaded: true })
        {
            _mirror.Activate();
            return;
        }

        var window = new MainWindow(Options, serial, EffectiveAdbPath, deviceLabel);
        window.Closed += OnMirrorClosed;
        _mirror = window;

        if (_manager is { IsVisible: true })
        {
            _manager.Hide();
        }

        window.Show();
        window.Activate();
    }

    public void UpdateAdbPath(string path, bool persist)
    {
        EffectiveAdbPath = path;
        if (persist)
        {
            Settings.AdbPath = path;
            Settings.Save();
        }

        _manager?.UseAdbPath(path);
    }

    public void SaveSettings()
    {
        Settings.Save();
    }

    /// <summary>
    /// Opens the settings page modally. Returns null when the dialog was already open or the user
    /// cancelled; otherwise the saved result includes whether to apply it to the running session.
    /// </summary>
    public SettingsResult? ShowSettings(Window owner, bool sessionActive = false)
    {
        if (_settingsWindow is { IsLoaded: true } existing)
        {
            existing.Activate();
            return null;
        }

        var window = new SettingsWindow(Settings, sessionActive)
        {
            Owner = owner,
        };

        _settingsWindow = window;
        try
        {
            var saved = window.ShowDialog() == true;
            if (saved)
            {
                WriteLog("settings saved");
            }

            return saved ? new SettingsResult(true, window.ApplyNow) : null;
        }
        finally
        {
            _settingsWindow = null;
        }
    }

    /// <summary>Close the mirror and show the device manager (used by the error card).</summary>
    public void SwitchToManager()
    {
        _switchToManager = true;
        if (_mirror is null)
        {
            _switchToManager = false;
            ShowManager();
            return;
        }

        _mirror.Close();
    }

    public void RequestQuit()
    {
        if (_quitting)
        {
            return;
        }

        _quitting = true;
        WriteLog("quit requested");
        Shutdown();
    }

    private void OnManagerClosed(object? sender, EventArgs e)
    {
        _manager = null;
        if (!_quitting)
        {
            RequestQuit();
        }
    }

    private void OnMirrorClosed(object? sender, EventArgs e)
    {
        _mirror = null;
        if (_quitting)
        {
            return;
        }

        if (_switchToManager)
        {
            _switchToManager = false;
            ShowManager();
            return;
        }

        if (_manager is null)
        {
            RequestQuit();
            return;
        }

        ShowManager();
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteLog("dispatcher exception: " + e.Exception);
        MessageBox.Show(e.Exception.Message, "Joruvo", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        WriteLog("unhandled exception: " + e.ExceptionObject);
    }

    internal static void WriteLog(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTime.Now:O} {message}{Environment.NewLine}");
        }
        catch
        {
            // Never let logging break shutdown.
        }
    }
}
