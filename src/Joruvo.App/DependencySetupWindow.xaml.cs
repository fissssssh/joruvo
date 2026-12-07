using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Joruvo.App.Interop;
using Joruvo.Core.Dependencies;

namespace Joruvo.App;

/// <summary>
/// Progressive, cancellable setup for the runtime dependencies. Downloads happen automatically when
/// opened from startup; the dialog can also be opened manually from the device manager to repair or
/// re-check an installation. Nothing is installed system-wide.
/// </summary>
public partial class DependencySetupWindow : Window
{
    private readonly DependencyManager _manager;
    private readonly App _app;
    private readonly bool _autoStart;
    private readonly List<DependencyRow> _rows;

    private CancellationTokenSource _cts = new();
    private DispatcherTimer? _autoCloseTimer;
    private bool _running;
    private bool _hasRun;
    private bool _closed;
    private bool _sourceReady;

    public DependencySetupWindow(App app, IReadOnlyList<DependencyKind> kinds, bool autoStart)
    {
        _app = app;
        InitializeComponent();
        _manager = app.Dependencies;
        _autoStart = autoStart;

        _rows = kinds
            .Distinct()
            .Select(kind => new DependencyRow(_manager.Check(kind)))
            .ToList();

        Items.ItemsSource = _rows;
        DependencyDirectoryText.Text = DependencyPaths.Root;
        AllReady = _rows.All(row => row.Present);
        UpdateSummary();
        PrimaryButton.Content = AllReady ? "关闭" : _autoStart ? "取消" : "开始下载";
        SourceBox.SelectedIndex = app.Settings.Dependencies.Source == DependencySourceMode.Official ? 1 : 0;
        _sourceReady = true;
    }

    /// <summary>True after the dialog closes when every dependency it knows about is usable.</summary>
    public bool AllReady { get; private set; }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowTheme.Apply(this);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_autoStart && !AllReady)
        {
            _ = StartAsync();
        }
    }

    /// <summary>Persists the new source immediately; a retry uses it without reopening the dialog.</summary>
    private void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_sourceReady)
        {
            return;
        }

        var mode = SourceBox.SelectedIndex == 1
            ? DependencySourceMode.Official
            : DependencySourceMode.Auto;
        _manager.SourceMode = mode;
        if (_app.Settings.Dependencies.Source != mode)
        {
            _app.Settings.Dependencies.Source = mode;
            _app.SaveSettings();
        }

        App.WriteLog("dependency source: " + DependencySourceModes.Describe(mode));
    }

    private async Task StartAsync()
    {
        if (_running || _closed)
        {
            return;
        }

        _running = true;
        _hasRun = true;
        AllReady = false;
        SourceBox.IsEnabled = false;
        ErrorBanner.Visibility = Visibility.Collapsed;
        RetryButton.Visibility = Visibility.Collapsed;
        PrimaryButton.Content = "取消";
        PrimaryButton.IsEnabled = true;

        foreach (var row in _rows.Where(row => !row.Present))
        {
            row.MarkQueued();
        }

        UpdateSummary();
        App.WriteLog(
            "dependency setup: started for " +
            string.Join(",", _rows.Where(row => !row.Present).Select(row => DependencyKinds.Id(row.Kind))));

        try
        {
            foreach (var row in _rows)
            {
                if (row.Present)
                {
                    continue;
                }

                _cts.Token.ThrowIfCancellationRequested();
                var progress = new Progress<DependencyProgress>(value => OnProgress(row, value));
                var result = await _manager.EnsureAsync(row.Kind, force: false, progress, _cts.Token);
                if (_closed)
                {
                    return;
                }

                if (result.Ready)
                {
                    row.MarkPresent(result.Path ?? _manager.Check(row.Kind).Path);
                }
                else
                {
                    row.MarkFailed(result.Error ?? "下载失败");
                }

                UpdateSummary();
            }
        }
        catch (OperationCanceledException)
        {
            App.WriteLog("dependency setup: cancelled");
            _running = false;
            Close();
            return;
        }
        catch (Exception ex)
        {
            App.WriteLog("dependency setup: unexpected failure: " + ex);
            ShowError("准备依赖时发生错误：" + ex.Message);
        }

        _running = false;
        SourceBox.IsEnabled = true;
        AllReady = _rows.All(row => row.Present);
        UpdateSummary();

        if (AllReady)
        {
            App.WriteLog("dependency setup: ready");
            PrimaryButton.Content = "完成";
            RetryButton.Visibility = Visibility.Collapsed;
            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _autoCloseTimer.Tick += (_, _) =>
            {
                _autoCloseTimer?.Stop();
                Close();
            };
            _autoCloseTimer.Start();
            return;
        }

        PrimaryButton.Content = "继续";
        RetryButton.Visibility = Visibility.Visible;
        var details = _rows
            .Where(row => !row.Present)
            .Select(row => $"{row.Title}：{row.Detail}");
        ShowError("以下依赖未能安装，可重试或继续使用（缺少的依赖会影响对应功能）：" +
                  Environment.NewLine +
                  string.Join(Environment.NewLine, details));
    }

    private void OnProgress(DependencyRow row, DependencyProgress progress)
    {
        if (_closed || !_running || row.Present)
        {
            return;
        }

        switch (progress.Phase)
        {
            case DependencyPhase.Preparing:
                row.MarkWorking("准备中", progress.Detail is { Length: > 0 } message ? message : null);
                break;
            case DependencyPhase.Downloading:
                var fraction = progress.Fraction;
                var detail = progress.TotalBytes is { } total
                    ? $"{FormatBytes(progress.BytesReceived)} / {FormatBytes(total)}"
                    : FormatBytes(progress.BytesReceived);
                if (fraction is { } value)
                {
                    row.MarkWorking($"下载中 {value:P0}", detail, value);
                }
                else
                {
                    row.MarkWorking("下载中", detail, indeterminate: true);
                }

                break;
            case DependencyPhase.Verifying:
                row.MarkWorking("校验中");
                break;
            case DependencyPhase.Extracting:
                row.MarkWorking("解压中");
                break;
            case DependencyPhase.Installing:
                row.MarkWorking("安装中");
                break;
            case DependencyPhase.Completed:
                row.MarkWorking("已完成");
                break;
            case DependencyPhase.Failed:
                row.MarkFailed(progress.Detail ?? "下载失败");
                break;
        }
    }

    private void UpdateSummary()
    {
        var missing = _rows.Count(row => !row.Present);
        if (_running)
        {
            SummaryText.Text = missing == 0 ? "正在检查…" : $"正在处理 {missing} 个依赖…";
        }
        else
        {
            SummaryText.Text = missing == 0 ? "全部就绪" : $"缺少 {missing} 个依赖";
        }
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        if (_running)
        {
            CancelDownload();
            return;
        }

        if (!AllReady && !_hasRun)
        {
            _ = StartAsync();
            return;
        }

        Close();
    }

    private void OnRetryClick(object sender, RoutedEventArgs e)
    {
        if (_running || _closed)
        {
            return;
        }

        _cts.Dispose();
        _cts = new CancellationTokenSource();
        ErrorBanner.Visibility = Visibility.Collapsed;
        _ = StartAsync();
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var directory = DependencyPaths.Root;
            Directory.CreateDirectory(directory);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + directory + "\"")
            {
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            ShowError("无法打开依赖目录：" + ex.Message);
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_running)
        {
            return;
        }

        e.Cancel = true;
        CancelDownload();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _autoCloseTimer?.Stop();
        _cts.Cancel();
        _cts.Dispose();
    }

    private void CancelDownload()
    {
        if (!_running)
        {
            return;
        }

        RetryButton.Visibility = Visibility.Collapsed;
        PrimaryButton.IsEnabled = false;
        PrimaryButton.Content = "正在取消…";
        _cts.Cancel();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBanner.Visibility = Visibility.Visible;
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
}
