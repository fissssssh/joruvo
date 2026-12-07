using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using Joruvo.App.Interop;
using Joruvo.Core.Updates;

namespace Joruvo.App;

/// <summary>
/// Release notes for an optional or mandatory update. Mandatory mode has no way back into the app:
/// the release page is opened in the browser and closing the dialog lets the caller exit.
/// </summary>
public partial class UpdateWindow : Window
{
    private readonly UpdateRelease _release;
    private readonly bool _mandatory;

    public UpdateWindow(UpdateCheckResult result, bool mandatory)
    {
        ArgumentNullException.ThrowIfNull(result);
        _release = result.Release ?? throw new ArgumentException("The result has no release.", nameof(result));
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
        ReleaseUrlText.Text = _release.ReleasePage.AbsoluteUri;
        ReleaseUrlText.ToolTip = _release.ReleasePage.AbsoluteUri;
        FooterHint.Text = mandatory
            ? "当前版本不再被支持。更新后重新启动应用；关闭此窗口将退出。"
            : "更新内容来自 GitHub Releases；程序不会自动下载或安装。";
        SecondaryButton.Content = mandatory ? "退出应用" : "稍后";
        PrimaryButton.Content = "打开发布页";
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

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowTheme.Apply(this);
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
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

        DialogResult = true;
    }

    private void OnSecondaryClick(object sender, RoutedEventArgs e)
    {
        if (_mandatory)
        {
            ExitRequested = true;
        }

        DialogResult = false;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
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
}
