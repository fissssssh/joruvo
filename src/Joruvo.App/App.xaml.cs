using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Joruvo.Core.Adb;
using Joruvo.Core.Dependencies;
using Joruvo.Core.Updates;

namespace Joruvo.App;

public partial class App : Application
{
    private const string NoDependencyDownloadVariable = "JORUVO_NO_DEP_DOWNLOAD";
    private const string NoUpdateCheckVariable = "JORUVO_NO_UPDATE_CHECK";

    private static readonly string LogPath = AppPaths.DefaultLogFile;
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(24);

    private readonly SemaphoreSlim _updateGate = new(1, 1);

    private DeviceManagerWindow? _manager;
    private MainWindow? _mirror;
    private SettingsWindow? _settingsWindow;
    private SingleInstanceGuard? _singleInstance;
    private HttpClient? _updateHttp;
    private bool _mandatoryUpdatePrompted;
    private bool _quitting;
    private bool _switchToManager;

    public AppOptions Options { get; private set; } = new();

    public AppSettings Settings { get; private set; } = new();

    public string EffectiveAdbPath { get; private set; } = "adb";

    /// <summary>Downloads missing adb/FFmpeg/scrcpy-server into the per-user dependency folder.</summary>
    public DependencyManager Dependencies { get; private set; } = null!;

    /// <summary>Latest successful check of this run; null until a check completes or after a restart.</summary>
    public UpdateCheckResult? LastUpdateResult { get; private set; }

    /// <summary>True when the command line or environment disables every update request.</summary>
    public bool UpdateChecksDisabled =>
        Options.NoUpdateCheck || IsEnvironmentFlagEnabled(NoUpdateCheckVariable);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = SingleInstanceGuard.Acquire();
        if (!_singleInstance.IsPrimary)
        {
            WriteLog("another instance is already running; exiting");
            try
            {
                MessageBox.Show(
                    "Joruvo 已经在运行。请切换到已打开的窗口；如需重新开始，请先关闭现有实例。",
                    "Joruvo",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch
            {
                // The message box is best effort, for example when launched without an interactive desktop.
            }

            _singleInstance.Dispose();
            _singleInstance = null;
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        Options = AppOptions.Parse();
        Settings = AppSettings.Load();
        Dependencies = new DependencyManager(sourceMode: Settings.Dependencies.Source);
        WriteLog(
            "dependency source: " +
            DependencySourceModes.Describe(DependencySourceModes.Resolve(Settings.Dependencies.Source)));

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
        StopBundledAdb();
        Dependencies?.Dispose();
        _updateHttp?.Dispose();
        _singleInstance?.Dispose();
        _singleInstance = null;
        base.OnExit(e);
    }

    /// <summary>
    /// Stops adb processes started from this program folder. The bundled adb server keeps
    /// <c>adb.exe</c> open, so an update or uninstall cannot replace the folder until it exits; an
    /// adb from an Android SDK or PATH elsewhere does not lock this folder and is left running.
    /// </summary>
    public void StopBundledAdb()
    {
        try
        {
            var stopped = AdbProcesses.KillFrom(AppContext.BaseDirectory);
            if (stopped > 0)
            {
                WriteLog($"stopped {stopped} bundled adb process(es)");
            }
        }
        catch (Exception ex)
        {
            WriteLog("stopping bundled adb failed: " + ex);
        }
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

    /// <summary>
    /// Checks GitHub Releases for a newer version on the configured update channel. Automatic checks
    /// are silent and throttled to once per day; manual checks always run and return a user-facing
    /// error on failure. A cached mandatory version bypasses the interval so a fresh policy decision
    /// is used before prompting. A manual check can use the not-yet-saved channel selection; that
    /// result is returned but not cached, so cancelling the settings dialog leaves no state behind.
    /// </summary>
    public async Task<UpdateCheckResult?> CheckForUpdatesAsync(
        bool manual,
        bool ignoreInterval = false,
        CancellationToken cancellationToken = default,
        UpdateChannel? channelOverride = null)
    {
        if (UpdateChecksDisabled)
        {
            return manual
                ? UpdateCheckResult.Failed(AppVersion.Current, "更新检查已被命令行参数或环境变量关闭。")
                : null;
        }

        if (!manual && !Settings.Update.AutoCheck)
        {
            return null;
        }

        var channel = channelOverride is { } requested && Enum.IsDefined(requested)
            ? requested
            : Settings.Update.Channel;

        // Results and the throttle belong to the channel that produced them; switching channels
        // must not wait for the previous channel's one-day interval to expire.
        var lastCheckChannel = Settings.Update.LastCheckChannel ?? UpdateSettings.DefaultChannel;
        var now = DateTimeOffset.UtcNow;
        if (!manual && !ignoreInterval && lastCheckChannel == channel &&
            Settings.Update.LastCheckUtc is { } lastCheck &&
            lastCheck <= now &&
            now - lastCheck < UpdateCheckInterval)
        {
            return null;
        }

        await _updateGate.WaitAsync(cancellationToken);
        try
        {
            _updateHttp ??= UpdateHttp.CreateClient(AppVersion.Current);
            var checker = new UpdateChecker(_updateHttp);
            UpdateCheckResult result;
            try
            {
                result = await checker.CheckAsync(AppVersion.Current, channel, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                result = UpdateCheckResult.Failed(AppVersion.Current, "更新检查失败：" + ex.Message);
            }

            if (result.Status != UpdateCheckStatus.Failed &&
                (channelOverride is null || channel == Settings.Update.Channel))
            {
                LastUpdateResult = result;
                Settings.Update.LastCheckUtc = DateTimeOffset.UtcNow;
                CacheUpdateResult(result, channel);
                Settings.Save();
            }

            WriteLog($"update check ({channel.ToString().ToLowerInvariant()}): " + DescribeUpdateResult(result));
            return result;
        }
        finally
        {
            _updateGate.Release();
        }
    }

    /// <summary>
    /// Switches the release series used by update checks. The cached release and the daily throttle
    /// belong to the previous channel, so they are discarded and the next automatic check runs
    /// immediately.
    /// </summary>
    public void SetUpdateChannel(UpdateChannel channel)
    {
        if (!Enum.IsDefined(channel))
        {
            channel = UpdateSettings.DefaultChannel;
        }

        var update = Settings.Update;
        if (update.Channel == channel)
        {
            return;
        }

        update.Channel = channel;
        update.LastCheckUtc = null;
        update.LastCheckChannel = null;
        ClearCachedUpdate();
        LastUpdateResult = null;
        WriteLog("update channel: " + channel.ToString().ToLowerInvariant());
    }

    /// <summary>Rebuilds the last seen release from settings without a network request.</summary>
    public UpdateCheckResult? GetCachedUpdateResult()
    {
        var update = Settings.Update;
        if (!update.HasCachedResultFor(update.Channel) ||
            !JoruvoVersion.TryParse(update.LatestVersion, out var latest) ||
            latest <= AppVersion.Current)
        {
            return null;
        }

        var minimum = JoruvoVersion.TryParse(update.MinimumVersion, out var parsedMinimum)
            ? parsedMinimum
            : (JoruvoVersion?)null;
        if (minimum is { } invalidMinimum && invalidMinimum > latest)
        {
            minimum = null;
        }
        var page = Uri.TryCreate(update.ReleaseUrl, UriKind.Absolute, out var parsedPage) &&
                   (parsedPage.Scheme == Uri.UriSchemeHttps || parsedPage.Scheme == Uri.UriSchemeHttp)
            ? parsedPage
            : UpdateChecker.DefaultReleasePage;
        UpdateAsset? installer = null;
        if (Uri.TryCreate(update.InstallerUrl, UriKind.Absolute, out var parsedInstaller) &&
            parsedInstaller.Scheme == Uri.UriSchemeHttps &&
            update.InstallerSha256 is { Length: 64 } installerSha &&
            installerSha.All(char.IsAsciiHexDigit))
        {
            installer = new UpdateAsset(
                $"Joruvo-{latest}-setup.exe",
                parsedInstaller,
                update.InstallerSize,
                installerSha.ToLowerInvariant());
        }

        var release = new UpdateRelease(
            latest,
            "Joruvo " + latest,
            string.Empty,
            page,
            null,
            update.Security ? UpdateSeverity.Security : UpdateSeverity.Normal,
            minimum,
            installer);

        return UpdateCheckResult.Available(AppVersion.Current, release);
    }

    /// <summary>Shows release notes for an optional update.</summary>
    public void ShowUpdateDetails(Window owner, UpdateCheckResult result)
    {
        if (result.Release is null)
        {
            return;
        }

        var window = new UpdateWindow(result, mandatory: false)
        {
            Owner = owner,
        };
        window.ShowDialog();
    }

    /// <summary>
    /// Blocks further use behind a mandatory update prompt. The window can download and verify the
    /// installer, or open the release page; closing the dialog exits the application. A failed check
    /// never reaches this method, so an offline machine can still start.
    /// </summary>
    public void PromptMandatoryUpdate(Window owner, UpdateCheckResult result)
    {
        if (_mandatoryUpdatePrompted || result.Release is null)
        {
            return;
        }

        _mandatoryUpdatePrompted = true;
        WriteLog("update: mandatory update prompt shown for " + result.Release.Version);
        var window = new UpdateWindow(result, mandatory: true)
        {
            Owner = owner,
        };
        window.ShowDialog();
        WriteLog("update: mandatory update prompt closed; exiting");
        RequestQuit();
    }

    private void CacheUpdateResult(UpdateCheckResult result, UpdateChannel channel)
    {
        var update = Settings.Update;
        update.LastCheckChannel = channel;
        if (result.Status == UpdateCheckStatus.UpToDate)
        {
            ClearCachedUpdate();
            return;
        }

        if (result.Release is not { } release)
        {
            return;
        }

        update.LatestVersion = release.Version.ToString();
        update.MinimumVersion = release.MinimumVersion?.ToString();
        update.ReleaseUrl = release.ReleasePage.AbsoluteUri;
        update.Security = release.Severity == UpdateSeverity.Security;
        update.InstallerUrl = release.Installer?.DownloadUrl.AbsoluteUri;
        update.InstallerSha256 = release.Installer?.Sha256;
        update.InstallerSize = release.Installer?.Size ?? 0;
    }

    private void ClearCachedUpdate()
    {
        var update = Settings.Update;
        update.LatestVersion = null;
        update.MinimumVersion = null;
        update.ReleaseUrl = null;
        update.Security = false;
        update.InstallerUrl = null;
        update.InstallerSha256 = null;
        update.InstallerSize = 0;
    }

    private static string DescribeUpdateResult(UpdateCheckResult result)
    {
        return result.Status switch
        {
            UpdateCheckStatus.UpToDate => "up to date (" + result.CurrentVersion + ")",
            UpdateCheckStatus.UpdateAvailable =>
                $"available {result.Release?.Version} (current {result.CurrentVersion})",
            UpdateCheckStatus.Mandatory =>
                $"mandatory {result.Release?.Version} (current {result.CurrentVersion})",
            _ => "failed: " + result.Error,
        };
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
    /// Lets the device manager re-read the update preferences after the settings dialog saved. A
    /// channel switch clears the cached release and the daily throttle, so this may start a check.
    /// </summary>
    public void OnSettingsSaved()
    {
        _manager?.RefreshUpdatesAfterSettings();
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
