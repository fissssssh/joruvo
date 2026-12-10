using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Joruvo.App.Interop;
using Joruvo.Core.Updates;

namespace Joruvo.App;

/// <summary>
/// Release notes for an optional or mandatory update. When the release publishes a setup executable
/// with a SHA-256 digest, the primary action downloads it directly and then runs it; otherwise the
/// release page remains the only route. Mandatory mode has no way back into the app.
/// </summary>
public partial class UpdateWindow : Window
{
    private readonly UpdateRelease _release;
    private readonly UpdateAsset? _installer;
    private readonly bool _mandatory;

    private CancellationTokenSource? _downloadCts;
    private string? _installerPath;
    private bool _downloading;
    private bool _downloaded;

    public UpdateWindow(UpdateCheckResult result, bool mandatory)
    {
        ArgumentNullException.ThrowIfNull(result);
        _release = result.Release ?? throw new ArgumentException("The result has no release.", nameof(result));
        _installer = _release.Installer;
        _mandatory = mandatory;
        InitializeComponent();

        Title = mandatory ? "Joruvo · 需要更新" : "Joruvo · 更新";
        HeadingText.Text = mandatory ? "需要更新" : "发现新版本";
        SubheadingText.Text = BuildSubheading(result);
        CurrentVersionText.Text = result.CurrentVersion.ToString();
        LatestVersionText.Text = _release.Version.ToString();
        PublishedText.Text = _release.PublishedAt is { } published
            ? published.ToLocalTime().ToString("yyyy-MM-dd")
            : "—";
        NotesText.Text = string.IsNullOrWhiteSpace(_release.Notes)
            ? "此版本没有附加发布说明。打开发布页查看完整内容。"
            : _release.Notes;
        SecurityBadge.Visibility = _release.Severity == UpdateSeverity.Security
            ? Visibility.Visible
            : Visibility.Collapsed;
        ReleasePageButton.ToolTip = _release.ReleasePage.AbsoluteUri;
        SecondaryButton.Content = mandatory ? "退出应用" : "稍后";
        PrimaryButton.Content = _installer is null ? "打开发布页" : "下载更新";
        ReleasePageButton.Visibility = _installer is null ? Visibility.Collapsed : Visibility.Visible;
        FooterHint.Text = BuildFooterHint();
    }

    /// <summary>True when the user closed a mandatory prompt and the application should exit.</summary>
    public bool ExitRequested { get; private set; }

    private string BuildSubheading(UpdateCheckResult result)
    {
        if (_mandatory)
        {
            return _release.MinimumVersion is { } minimum
                ? $"当前 {result.CurrentVersion} 低于此版本要求的最低版本 {minimum}，请更新后继续使用。"
                : $"当前 {result.CurrentVersion} 需要更新后继续使用。";
        }

        return _release.Severity == UpdateSeverity.Security
            ? "此次更新包含安全修复，建议尽快更新。"
            : "建议更新到最新版本；更新前请保存正在进行的工作。";
    }

    private string BuildFooterHint()
    {
        if (_installer is null)
        {
            return _mandatory
                ? "当前版本不再被支持。更新后重新启动应用；关闭此窗口将退出。"
                : "更新内容来自 GitHub Releases；程序不会自动下载或安装。";
        }

        var size = _installer.Size > 0 ? $"（{FormatSize(_installer.Size)}）" : string.Empty;
        return _mandatory
            ? $"当前版本不再被支持。下载并安装更新{size}后继续使用；关闭此窗口将退出。"
            : $"点击“下载更新”获取安装包{size}，下载后校验 SHA-256；安装程序启动时 Joruvo 会退出。";
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowTheme.Apply(this);
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        if (_downloading)
        {
            return;
        }

        if (_installer is null)
        {
            OpenReleasePage(closeWhenOptional: true);
            return;
        }

        if (_downloaded)
        {
            RunInstaller();
            return;
        }

        _ = DownloadAsync();
    }

    private void OnSecondaryClick(object sender, RoutedEventArgs e)
    {
        if (_downloading)
        {
            CancelDownload();
            return;
        }

        if (_mandatory)
        {
            ExitRequested = true;
        }

        DialogResult = false;
    }

    private void OnReleasePageClick(object sender, RoutedEventArgs e)
    {
        OpenReleasePage(closeWhenOptional: false);
    }

    private void OpenReleasePage(bool closeWhenOptional)
    {
        if (!TryOpenReleasePage())
        {
            return;
        }

        if (_mandatory)
        {
            PrimaryButton.Content = "重新打开发布页";
            FooterHint.Text = "已打开下载页。安装或解压新版本后，关闭此窗口并重新启动应用。";
            return;
        }

        if (closeWhenOptional)
        {
            DialogResult = true;
        }
    }

    private async Task DownloadAsync()
    {
        if (_installer is null || _downloading)
        {
            return;
        }

        _downloading = true;
        _downloadCts = new CancellationTokenSource();
        PrimaryButton.IsEnabled = false;
        SecondaryButton.Content = "取消下载";
        FooterHint.Text = "正在下载安装包；完成后校验 SHA-256，即可启动安装程序。";
        DownloadProgressBar.Foreground = (Brush)FindResource("AccentBrush");
        DownloadProgressBar.Visibility = Visibility.Visible;
        DownloadProgressBar.IsIndeterminate = _installer.Size <= 0;
        DownloadProgressBar.Value = 0;
        SetDownloadStatus("正在连接 GitHub…", "MutedBrush");

        var destination = Path.Combine(
            AppPaths.UpdatesDirectory,
            $"Joruvo-{_release.Version}-setup.exe");
        try
        {
            using var http = UpdateHttp.CreateDownloadClient(AppVersion.Current);
            var downloader = new UpdateDownloader(http);
            var progress = new Progress<UpdateDownloadProgress>(value =>
                Dispatcher.BeginInvoke(() => OnDownloadProgress(value)));
            var downloaded = await downloader.DownloadAsync(
                _installer,
                destination,
                progress,
                _downloadCts.Token);

            if (!IsLoaded)
            {
                return;
            }

            _installerPath = downloaded.Path;
            _downloaded = true;
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 1;
            DownloadProgressBar.Foreground = (Brush)FindResource("LiveBrush");
            SetDownloadStatus(
                $"安装包已下载并通过 SHA-256 校验（{FormatSize(downloaded.Size)}）。",
                "LiveBrush");
            FooterHint.Text = "点击“安装并重启”启动安装程序；Joruvo 会退出，安装完成后自动启动新版本。";
        }
        catch (OperationCanceledException)
        {
            if (IsLoaded)
            {
                ResetDownloadState("已取消下载。", "MutedBrush");
            }
        }
        catch (Exception ex)
        {
            if (IsLoaded)
            {
                ResetDownloadState("下载失败：" + ex.Message, "DangerBrush");
            }
        }
        finally
        {
            _downloading = false;
            _downloadCts?.Dispose();
            _downloadCts = null;
            if (IsLoaded)
            {
                PrimaryButton.IsEnabled = true;
                PrimaryButton.Content = _downloaded ? "安装并重启" : "下载更新";
                SecondaryButton.IsEnabled = true;
                SecondaryButton.Content = _mandatory ? "退出应用" : "稍后";
            }
        }
    }

    private void OnDownloadProgress(UpdateDownloadProgress progress)
    {
        if (!IsLoaded || _downloaded)
        {
            return;
        }

        DownloadProgressBar.Visibility = Visibility.Visible;
        var total = progress.TotalBytes;
        if (total is > 0)
        {
            var fraction = Math.Clamp((double)progress.ReceivedBytes / total.Value, 0, 1);
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = fraction;
            SetDownloadStatus(
                $"正在下载 {FormatSize(progress.ReceivedBytes)} / {FormatSize(total.Value)}（{fraction * 100:0}%）",
                "InfoBrush");
        }
        else
        {
            DownloadProgressBar.IsIndeterminate = true;
            SetDownloadStatus($"正在下载 {FormatSize(progress.ReceivedBytes)}…", "InfoBrush");
        }
    }

    private void CancelDownload()
    {
        if (_downloadCts is null)
        {
            return;
        }

        SecondaryButton.IsEnabled = false;
        SecondaryButton.Content = "正在取消…";
        _downloadCts.Cancel();
    }

    private void RunInstaller()
    {
        if (_installerPath is null || !File.Exists(_installerPath))
        {
            _downloaded = false;
            PrimaryButton.Content = "下载更新";
            ResetDownloadState("安装包文件不存在，请重新下载。", "DangerBrush");
            return;
        }

        if (!_mandatory)
        {
            var answer = MessageBox.Show(
                this,
                "安装程序将启动，Joruvo 会退出以便替换文件；安装完成后会自动启动新版本。继续吗？",
                "Joruvo · 更新",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        // The bundled adb server keeps tools\adb\adb.exe open, which blocks Setup from replacing the
        // program folder; stop it (and any adb shell clients) before starting the installer.
        var app = Application.Current as App;
        app?.StopBundledAdb();

        try
        {
            Process.Start(new ProcessStartInfo(_installerPath)
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                "无法启动安装程序：\n" + ex.Message + "\n\n可以手动运行：\n" + _installerPath,
                "Joruvo",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (app is not null)
        {
            app.RequestQuit();
        }
        else
        {
            Application.Current.Shutdown();
        }
    }

    private void ResetDownloadState(string message, string brushKey)
    {
        DownloadProgressBar.Visibility = Visibility.Collapsed;
        DownloadProgressBar.IsIndeterminate = false;
        DownloadProgressBar.Value = 0;
        FooterHint.Text = BuildFooterHint();
        SetDownloadStatus(message, brushKey);
    }

    private void SetDownloadStatus(string message, string brushKey)
    {
        DownloadStatusText.Text = message;
        DownloadStatusText.Foreground = (Brush)FindResource(brushKey);
        DownloadStatusText.Visibility = Visibility.Visible;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _downloadCts?.Cancel();
        if (_mandatory && DialogResult is null)
        {
            ExitRequested = true;
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_mandatory)
        {
            DialogResult = false;
            e.Handled = true;
        }
    }

    private bool TryOpenReleasePage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_release.ReleasePage.AbsoluteUri)
            {
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                "无法打开发布页：\n" + ex.Message + "\n\n可以手动访问：\n" + _release.ReleasePage,
                "Joruvo",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }
    }

    private static string FormatSize(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024)
        {
            return $"{bytes / 1024d / 1024 / 1024:0.#} GB";
        }

        if (bytes >= 1024 * 1024)
        {
            return $"{bytes / 1024d / 1024:0.#} MB";
        }

        return bytes >= 1024 ? $"{bytes / 1024d:0.#} KB" : $"{bytes} B";
    }
}
