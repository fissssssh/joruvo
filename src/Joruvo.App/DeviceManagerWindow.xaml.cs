using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Joruvo.App.Interop;
using Joruvo.Core.Adb;
using Microsoft.Win32;

namespace Joruvo.App;

public partial class DeviceManagerWindow : Window
{
    private readonly AppSettings _settings;
    private readonly App _app;
    private readonly ObservableCollection<DeviceItem> _items = [];
    private readonly Dictionary<string, DeviceItem> _itemsBySerial = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AdbDeviceDetails> _details = new(StringComparer.Ordinal);
    private readonly HashSet<string> _detailLoading = new(StringComparer.Ordinal);

    private IReadOnlyList<AdbDevice> _lastRawDevices = [];
    private int _hiddenDetectedCount;
    private AdbClient _adb;
    private AdbDeviceMonitor _monitor;
    private DeviceItem? _selectedItem;
    private string? _pendingSerial;
    private string? _adbVersion;
    private bool _loaded;
    private bool _monitorStarted;
    private bool _scanning;
    private bool _firstScanDone;
    private bool _versionLoaded;
    private bool _bannerDismissed;
    private bool _bannerActionIsAdb;
    private string? _lastBannerMessage;
    private bool _fadePlayed;

    public DeviceManagerWindow(AppSettings settings, string adbPath)
    {
        InitializeComponent();
        _settings = settings;
        _app = (App)Application.Current;
        _adb = new AdbClient(adbPath);
        _monitor = CreateMonitor(_adb);
        DeviceList.ItemsSource = _items;
        _pendingSerial = settings.LastDeviceSerial;
    }

    public void RefreshOnShow()
    {
        if (_loaded)
        {
            UpdateMirrorConfig();
            _ = RefreshAsync(userInitiated: false);
        }
    }

    /// <summary>Switch to a user-picked adb.exe and restart scanning without restarting the app.</summary>
    public void UseAdbPath(string path)
    {
        DetachMonitor(_monitor);
        _ = DisposeMonitorAsync(_monitor);

        _adb = new AdbClient(path);
        _monitor = CreateMonitor(_adb);
        _versionLoaded = false;
        _adbVersion = null;
        _firstScanDone = false;
        _bannerDismissed = false;
        _details.Clear();
        _items.Clear();
        _itemsBySerial.Clear();
        _lastRawDevices = [];
        _hiddenDetectedCount = 0;
        _selectedItem = null;
        DeviceList.SelectedItem = null;
        HideBanner();
        HideDetail();
        UpdateAdbFooter();
        UpdateEmptyState();
        UpdateScanFooter();

        if (_monitorStarted)
        {
            _monitor.Start();
        }

        _ = RefreshAsync(userInitiated: true);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowTheme.Apply(this);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        if (!_fadePlayed)
        {
            _fadePlayed = true;
            Opacity = 0;
            BeginAnimation(
                OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                });
        }

        UpdateAdbFooter();
        UpdateEmptyState();
        UpdateScanFooter();
        UpdateMirrorConfig();

        if (!_monitorStarted)
        {
            _monitorStarted = true;
            _monitor.Start();
        }
    }

    private void UpdateMirrorConfig()
    {
        MirrorConfigText.Text = "投屏参数：" + _settings.Mirror.Describe();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_app.ShowSettings(this)?.Saved == true)
        {
            UpdateMirrorConfig();
        }
    }

    private AdbDeviceMonitor CreateMonitor(AdbClient adb)
    {
        var monitor = new AdbDeviceMonitor(adb, TimeSpan.FromSeconds(2));
        monitor.DevicesChanged += OnDevicesChanged;
        monitor.ErrorChanged += OnMonitorErrorChanged;
        monitor.Scanned += OnScanned;
        return monitor;
    }

    private void DetachMonitor(AdbDeviceMonitor monitor)
    {
        monitor.DevicesChanged -= OnDevicesChanged;
        monitor.ErrorChanged -= OnMonitorErrorChanged;
        monitor.Scanned -= OnScanned;
    }

    private static async Task DisposeMonitorAsync(AdbDeviceMonitor monitor)
    {
        try
        {
            await monitor.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // Background teardown is best effort.
        }
    }

    private void OnDevicesChanged(IReadOnlyList<AdbDevice> devices)
    {
        Dispatch(() => ApplyDevices(devices));
    }

    private void OnMonitorErrorChanged(Exception? exception)
    {
        Dispatch(() =>
        {
            if (exception is null)
            {
                _lastBannerMessage = null;
                HideBanner();
            }
            else
            {
                var changed = !string.Equals(_lastBannerMessage, exception.Message, StringComparison.Ordinal);
                _lastBannerMessage = exception.Message;
                if (changed || !_bannerDismissed)
                {
                    _bannerDismissed = false;
                    ShowBanner(exception);
                }
            }

            UpdateEmptyState();
        });
    }

    private void OnScanned()
    {
        Dispatch(() =>
        {
            _firstScanDone = true;
            UpdateEmptyState();
            UpdateScanFooter();

            if (_monitor.LastError is null && !_versionLoaded)
            {
                _ = LoadAdbVersionAsync();
            }
        });
    }

    private async Task RefreshAsync(bool userInitiated)
    {
        if (_scanning || !_loaded)
        {
            return;
        }

        _scanning = true;
        if (userInitiated)
        {
            RefreshButton.IsEnabled = false;
            EmptyRescanButton.IsEnabled = false;
            RefreshButton.Content = "扫描中";
        }

        UpdateScanFooter();

        try
        {
            await _monitor.RefreshAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            ShowBanner(ex);
        }
        finally
        {
            _scanning = false;
            RefreshButton.IsEnabled = true;
            EmptyRescanButton.IsEnabled = true;
            RefreshButton.Content = "刷新";
            UpdateScanFooter();
        }
    }

    private void ApplyDevices(IReadOnlyList<AdbDevice> devices)
    {
        _lastRawDevices = devices.ToList();
        var visible = devices
            .Where(device => !_settings.IsDeviceHidden(device.Serial))
            .ToList();
        _hiddenDetectedCount = devices.Count - visible.Count;

        var ordered = visible
            .OrderBy(device => device.Kind switch
            {
                AdbDeviceKind.Usb => 0,
                AdbDeviceKind.Wireless => 1,
                AdbDeviceKind.Emulator => 2,
                _ => 3,
            })
            .ThenBy(device => device.IsUsable ? 0 : 1)
            .ThenBy(device => device.Model ?? device.Serial, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var incoming = ordered.Select(device => device.Serial).ToHashSet(StringComparer.Ordinal);

        foreach (var serial in _itemsBySerial.Keys.Where(serial => !incoming.Contains(serial)).ToList())
        {
            var stale = _itemsBySerial[serial];
            _items.Remove(stale);
            _itemsBySerial.Remove(serial);
            if (ReferenceEquals(_selectedItem, stale))
            {
                _selectedItem = null;
            }
        }

        foreach (var device in ordered)
        {
            if (_itemsBySerial.TryGetValue(device.Serial, out var item))
            {
                item.Update(device);
            }
            else
            {
                item = new DeviceItem(device);
                if (_details.TryGetValue(device.Serial, out var cached))
                {
                    item.UpdateDetails(cached);
                }

                _itemsBySerial[device.Serial] = item;
                _items.Add(item);
            }
        }

        for (var index = 0; index < ordered.Count; index++)
        {
            var item = _itemsBySerial[ordered[index].Serial];
            var current = _items.IndexOf(item);
            if (current != index)
            {
                _items.Move(current, index);
            }
        }

        DeviceCountText.Text = $"{_items.Count} 个连接";
        var hasDevices = _items.Count > 0;
        ContentPanel.Visibility = hasDevices ? Visibility.Visible : Visibility.Collapsed;
        EmptyPanel.Visibility = hasDevices ? Visibility.Collapsed : Visibility.Visible;

        if (hasDevices)
        {
            var target =
                Find(_pendingSerial) ??
                Find(_selectedItem?.Serial) ??
                Find(_settings.LastDeviceSerial) ??
                _items.FirstOrDefault(item => item.IsUsable) ??
                _items[0];

            _pendingSerial = null;
            if (!ReferenceEquals(DeviceList.SelectedItem, target))
            {
                DeviceList.SelectedItem = target;
            }
            else
            {
                _selectedItem = target;
                UpdateDetail();
            }
        }
        else
        {
            DeviceList.SelectedItem = null;
            _selectedItem = null;
            HideDetail();
        }

        UpdateHiddenControls();
        UpdateEmptyState();
        _ = LoadMissingDetailsAsync();
    }

    private void UpdateHiddenControls()
    {
        var totalHidden = _settings.HiddenDeviceSerials.Count;
        var listCount = _hiddenDetectedCount > 0 ? _hiddenDetectedCount : totalHidden;

        if (listCount > 0)
        {
            RestoreHiddenButton.Content = $"恢复隐藏 ({listCount})";
            RestoreHiddenButton.Visibility = Visibility.Visible;
        }
        else
        {
            RestoreHiddenButton.Visibility = Visibility.Collapsed;
        }

        if (_hiddenDetectedCount > 0)
        {
            EmptyRestoreHiddenButton.Content = "恢复已隐藏设备";
            EmptyRestoreHiddenButton.Visibility = Visibility.Visible;
        }
        else if (totalHidden > 0)
        {
            EmptyRestoreHiddenButton.Content = $"恢复隐藏 ({totalHidden})";
            EmptyRestoreHiddenButton.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyRestoreHiddenButton.Visibility = Visibility.Collapsed;
        }
    }

    private DeviceItem? Find(string? serial)
    {
        return serial is not null && _itemsBySerial.TryGetValue(serial, out var item) ? item : null;
    }

    private async Task LoadMissingDetailsAsync()
    {
        foreach (var item in _items.ToList())
        {
            if (!item.IsUsable || _details.ContainsKey(item.Serial) || !_detailLoading.Add(item.Serial))
            {
                continue;
            }

            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var details = await _adb.GetDeviceDetailsAsync(item.Serial, timeout.Token).ConfigureAwait(true);
                _details[item.Serial] = details;
                item.UpdateDetails(details);
                if (_selectedItem is not null)
                {
                    UpdateDetail();
                }
            }
            catch
            {
                _details[item.Serial] = AdbDeviceDetails.Empty;
                item.UpdateDetails(AdbDeviceDetails.Empty);
                if (_selectedItem is not null)
                {
                    UpdateDetail();
                }
            }
            finally
            {
                _detailLoading.Remove(item.Serial);
            }
        }
    }

    private async Task LoadAdbVersionAsync()
    {
        if (_versionLoaded)
        {
            return;
        }

        _versionLoaded = true;
        try
        {
            var version = await _adb.GetVersionAsync().ConfigureAwait(true);
            _adbVersion = version
                .Replace("Android Debug Bridge version ", "adb ", StringComparison.OrdinalIgnoreCase)
                .Replace("Version ", string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            _versionLoaded = false;
        }

        UpdateAdbFooter();
    }

    private void UpdateAdbFooter()
    {
        var exists = AdbLocator.Exists(_adb.AdbPath);
        var path = _adb.AdbPath;
        var display = path;
        if (path.Length > 58)
        {
            var directory = Path.GetDirectoryName(path);
            display = "…" + (directory is null ? path[^28..] : Path.Combine(Path.GetFileName(directory), Path.GetFileName(path)));
        }

        AdbStatusText.Text = _adbVersion is null
            ? (exists ? $"adb · {display}" : $"未找到 adb · {display}")
            : $"{_adbVersion} · {display}";
        AdbStateDot.Fill = exists
            ? (Brush)FindResource("AccentBrush")
            : (Brush)FindResource("DangerBrush");
        ChooseAdbButton.Visibility = exists ? Visibility.Collapsed : Visibility.Visible;
        EmptyChooseAdbButton.Visibility = exists ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateEmptyState()
    {
        UpdateHiddenControls();
        if (_items.Count > 0)
        {
            return;
        }

        EmptyPanel.Visibility = Visibility.Visible;
        ContentPanel.Visibility = Visibility.Collapsed;

        var error = _monitor.LastError;
        if (!_firstScanDone)
        {
            EmptyTitle.Text = "正在检测设备…";
            EmptySubtitle.Text = "正在通过 adb 扫描 USB 设备，请保持手机解锁并连接数据线。";
            EmptyStatusText.Text = "正在扫描 USB 设备…";
            return;
        }

        if (error is not null)
        {
            var info = AdbErrorInfo.Describe(error);
            EmptyTitle.Text = info.Title;
            EmptySubtitle.Text = info.Detail;
            EmptyStatusText.Text = info.AdbMissing ? "未找到 adb，请先选择 adb.exe" : "扫描失败 · 点击“重新扫描”重试";
            return;
        }

        if (_hiddenDetectedCount > 0)
        {
            EmptyTitle.Text = $"已隐藏 {_hiddenDetectedCount} 台设备";
            EmptySubtitle.Text = "当前检测到的设备均已从列表移除。点击“恢复已隐藏设备”可重新显示，或通过无线调试连接其他设备。";
            EmptyStatusText.Text = _monitor.LastScanAt is { } hiddenLast
                ? $"上次扫描 {hiddenLast.ToLocalTime():HH:mm:ss} · 已隐藏 {_hiddenDetectedCount} 台设备"
                : $"已隐藏 {_hiddenDetectedCount} 台设备";
            return;
        }

        EmptyTitle.Text = "未检测到设备";
        EmptySubtitle.Text = "用 USB 数据线连接手机并开启 USB 调试；Android 11+ 也可以直接使用无线调试。";
        EmptyStatusText.Text = _monitor.LastScanAt is { } last
            ? $"上次扫描 {last.ToLocalTime():HH:mm:ss} · 未发现设备"
            : "尚未扫描";
    }

    private void UpdateScanFooter()
    {
        if (_scanning)
        {
            ScanStatusText.Text = "正在扫描…";
            return;
        }

        if (_monitor.LastError is not null)
        {
            ScanStatusText.Text = "扫描失败 · F5 重试";
            return;
        }

        ScanStatusText.Text = _monitor.LastScanAt is { } last
            ? $"上次扫描 {last.ToLocalTime():HH:mm:ss} · F5 刷新 · Enter 投屏 · F3 设置"
            : "F5 刷新 · Enter 投屏 · F3 设置";
    }

    private void ShowBanner(Exception exception)
    {
        var info = AdbErrorInfo.Describe(exception);
        _bannerActionIsAdb = info.AdbMissing;

        Banner.Visibility = Visibility.Visible;
        BannerTitle.Text = info.Title;
        BannerDetail.Text = info.Detail;
        BannerAction.Content = info.AdbMissing ? "自动下载" : "重试";

        var danger = info.AdbMissing || info.Unauthorized;
        Banner.Background = (Brush)FindResource(danger ? "DangerSoftBrush" : "WarningSoftBrush");
        Banner.BorderBrush = (Brush)FindResource(danger ? "DangerBorderBrush" : "BorderStrongBrush");
        BannerAccent.Background = (Brush)FindResource(danger ? "DangerBrush" : "WarningBrush");
        BannerTitle.Foreground = (Brush)FindResource(danger ? "DangerBrush" : "WarningBrush");
    }

    private void HideBanner()
    {
        Banner.Visibility = Visibility.Collapsed;
        _bannerActionIsAdb = false;
    }

    private void OnDeviceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedItem = DeviceList.SelectedItem as DeviceItem;
        if (_selectedItem is not null)
        {
            _settings.LastDeviceSerial = _selectedItem.Serial;
        }

        UpdateDetail();

        if (_selectedItem is { IsUsable: true } item &&
            item.Details is null &&
            !_detailLoading.Contains(item.Serial))
        {
            _ = LoadMissingDetailsAsync();
        }
    }

    private void UpdateDetail()
    {
        if (_selectedItem is null)
        {
            HideDetail();
            return;
        }

        var item = _selectedItem;
        DetailEmpty.Visibility = Visibility.Collapsed;
        DetailScroll.Visibility = Visibility.Visible;

        DetailModel.Text = item.ModelText;
        DetailSerial.Text = item.Serial;
        DetailKindBadge.Background = item.KindBackground;
        DetailKindText.Foreground = item.KindForeground;
        DetailKindText.Text = item.KindText;
        DetailStateBadge.Background = item.StatusBackground;
        DetailStateText.Foreground = item.StatusForeground;
        DetailStateText.Text = item.StateText;

        InfoConnection.Text = item.KindText;
        InfoAndroid.Text = item.Details is null
            ? (item.IsUsable ? "读取中…" : "—")
            : item.Details.AndroidDescription ?? "—";
        InfoResolution.Text = item.Details is null
            ? (item.IsUsable ? "读取中…" : "—")
            : item.Details.Resolution ?? "—";
        InfoDensity.Text = item.Details?.Density is { } density
            ? $"{density} dpi"
            : item.Details is null && item.IsUsable ? "读取中…" : "—";
        InfoModel.Text = item.Details?.Model ?? item.Device.Model ?? "—";
        InfoManufacturer.Text = item.Details?.Manufacturer ?? "—";

        StartMirrorButton.IsEnabled = item.IsUsable;
        StartMirrorButton.Content = item.IsUsable
            ? "开始投屏"
            : item.Device.State switch
            {
                AdbDeviceState.Unauthorized => "等待手机授权",
                AdbDeviceState.NoPermissions => "无 USB 访问权限",
                AdbDeviceState.Offline => "设备离线",
                _ => "设备不可用",
            };

        DetailRefreshButton.IsEnabled = item.IsUsable;
        var wirelessSibling = item.Device.Kind == AdbDeviceKind.Usb ? FindWirelessSibling(item) : null;
        WifiButton.Content = wirelessSibling is null ? "通过 Wi-Fi 连接" : "Wi-Fi 已连接";
        WifiButton.IsEnabled = wirelessSibling is null;
        WifiButton.Visibility = item.IsUsable && item.Device.Kind == AdbDeviceKind.Usb
            ? Visibility.Visible
            : Visibility.Collapsed;
        DisconnectButton.Visibility = item.IsWireless
            ? Visibility.Visible
            : Visibility.Collapsed;
        RemoveDeviceButton.Visibility = Visibility.Visible;
        RemoveDeviceButton.ToolTip = item.IsWireless
            ? "断开无线连接并从列表隐藏，之后可随时恢复显示"
            : "从当前设备列表中隐藏此设备，之后可随时恢复显示";

        Grid.SetColumn(WifiButton, 0);
        Grid.SetColumnSpan(WifiButton, 1);
        Grid.SetColumn(DisconnectButton, 0);
        Grid.SetColumnSpan(DisconnectButton, 1);

        var hasLeftAction = WifiButton.Visibility == Visibility.Visible ||
                            DisconnectButton.Visibility == Visibility.Visible;
        if (hasLeftAction)
        {
            Grid.SetColumn(RemoveDeviceButton, 2);
            Grid.SetColumnSpan(RemoveDeviceButton, 1);
        }
        else
        {
            Grid.SetColumn(RemoveDeviceButton, 0);
            Grid.SetColumnSpan(RemoveDeviceButton, 3);
        }

        if (!item.IsUsable)
        {
            var hint = AdbErrorInfo.DescribeDevice(item.Device);
            DetailHintTitle.Text = hint.Title;
            DetailHintTitle.Foreground = (Brush)FindResource("WarningBrush");
            DetailHintText.Text = hint.Detail;
            DetailHintCard.Background = (Brush)FindResource("WarningSoftBrush");
            DetailHintCard.BorderBrush = (Brush)FindResource("BorderStrongBrush");
        }
        else if (item.IsWireless)
        {
            var isMdns = AdbDeviceKinds.IsMdnsSerial(item.Serial);
            DetailHintTitle.Text = isMdns ? "无线调试已连接（mDNS）" : "无线连接已建立";
            DetailHintTitle.Foreground = (Brush)FindResource("InfoBrush");
            DetailHintText.Text = isMdns
                ? "延迟取决于 Wi-Fi 质量，建议 5 GHz；若不想在列表中显示此设备，可点击“移除设备”将其隐藏（随时可恢复）。"
                : "延迟取决于 Wi-Fi 质量，建议 5 GHz；投屏期间保持手机解锁并靠近路由器。";
            DetailHintCard.Background = (Brush)FindResource("InfoSoftBrush");
            DetailHintCard.BorderBrush = (Brush)FindResource("BorderStrongBrush");
        }
        else if (wirelessSibling is not null)
        {
            DetailHintTitle.Text = "同一设备已通过 Wi-Fi 连接";
            DetailHintTitle.Foreground = (Brush)FindResource("AccentBrush");
            DetailHintText.Text = "可以拔掉数据线继续 Wi-Fi 投屏，或直接选择 Wi-Fi 连接。";
            DetailHintCard.Background = (Brush)FindResource("AccentSoftBrush");
            DetailHintCard.BorderBrush = (Brush)FindResource("AccentBorderBrush");
        }
        else
        {
            DetailHintTitle.Text = "还可以无线投屏";
            DetailHintTitle.Foreground = (Brush)FindResource("AccentBrush");
            DetailHintText.Text = "点击“通过 Wi-Fi 连接”，按提示开启 adb TCP 模式，成功后即可拔掉数据线。";
            DetailHintCard.Background = (Brush)FindResource("AccentSoftBrush");
            DetailHintCard.BorderBrush = (Brush)FindResource("AccentBorderBrush");
        }
    }

    private DeviceItem? FindWirelessSibling(DeviceItem usb)
    {
        var model = usb.Details?.Model ?? usb.Device.Model;
        if (string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        return _items.FirstOrDefault(other =>
            other.IsWireless &&
            other.IsUsable &&
            string.Equals(other.Details?.Model ?? other.Device.Model, model, StringComparison.OrdinalIgnoreCase));
    }

    private void HideDetail()
    {
        DetailEmpty.Visibility = Visibility.Visible;
        DetailScroll.Visibility = Visibility.Collapsed;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        _bannerDismissed = false;
        await RefreshAsync(userInitiated: true);
    }

    private async void OnWirelessClick(object sender, RoutedEventArgs e)
    {
        var usb = _selectedItem?.Device is { IsUsable: true } selected && selected.Kind == AdbDeviceKind.Usb
            ? selected
            : _items.Select(item => item.Device)
                .FirstOrDefault(device => device.IsUsable && device.Kind == AdbDeviceKind.Usb);

        var window = new WirelessWindow(_adb, _settings, usb)
        {
            Owner = this,
        };

        var connected = window.ShowDialog() == true;
        if (connected)
        {
            _pendingSerial = window.ConnectedEndpoint;
            if (!string.IsNullOrWhiteSpace(window.ConnectedEndpoint) &&
                _settings.UnhideDevice(window.ConnectedEndpoint))
            {
                _app.SaveSettings();
            }

            _bannerDismissed = false;
            await RefreshAsync(userInitiated: true);
        }
    }

    private async void OnDisconnectClick(object sender, RoutedEventArgs e)
    {
        var item = _selectedItem;
        if (item is null || !item.IsWireless)
        {
            return;
        }

        DisconnectButton.IsEnabled = false;
        try
        {
            var result = await _adb.DisconnectDeviceAsync(item.Serial).ConfigureAwait(true);
            await RefreshAsync(userInitiated: false);

            var stillPresent = _lastRawDevices.Any(device =>
                string.Equals(device.Serial, item.Serial, StringComparison.Ordinal));
            if (AdbDeviceKinds.IsMdnsSerial(item.Serial) && stillPresent)
            {
                ScanStatusText.Text = "手机仍开启无线调试时 adb 会自动重连；点击“移除设备”可从列表隐藏";
            }
            else
            {
                ScanStatusText.Text = result.Success
                    ? $"已断开 {item.Serial}"
                    : result.CombinedOutput.Trim();
            }
        }
        catch (Exception ex)
        {
            ShowBanner(ex);
        }
        finally
        {
            DisconnectButton.IsEnabled = true;
        }
    }

    private async void OnRemoveDeviceItemClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button { Tag: DeviceItem item })
        {
            await RemoveDeviceAsync(item);
        }
    }

    private async void OnRemoveSelectedDeviceClick(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is { } item)
        {
            await RemoveDeviceAsync(item);
        }
    }

    private async Task RemoveDeviceAsync(DeviceItem item)
    {
        _settings.HideDevice(item.Serial);
        _app.SaveSettings();
        ApplyDevices(_lastRawDevices);

        if (item.IsWireless)
        {
            try
            {
                await _adb.DisconnectDeviceAsync(item.Serial).ConfigureAwait(true);
            }
            catch
            {
                // Device is already hidden from the list; disconnect is best effort.
            }

            await RefreshAsync(userInitiated: false);
            ScanStatusText.Text = $"已移除 {item.ModelText} · 点击“恢复隐藏”可重新显示";
        }
        else
        {
            ScanStatusText.Text = $"已从列表移除 {item.ModelText} · 点击“恢复隐藏”可重新显示";
        }
    }

    private async void OnRestoreHiddenClick(object sender, RoutedEventArgs e)
    {
        var restored = _settings.RestoreHiddenDevices();
        _app.SaveSettings();
        ApplyDevices(_lastRawDevices);
        if (restored > 0)
        {
            ScanStatusText.Text = $"已恢复 {restored} 台隐藏设备";
        }

        await RefreshAsync(userInitiated: false);
    }

    private async void OnDetailRefreshClick(object sender, RoutedEventArgs e)
    {
        var item = _selectedItem;
        if (item is null || !item.IsUsable)
        {
            return;
        }

        _details.Remove(item.Serial);
        item.UpdateDetails(null);
        UpdateDetail();
        await LoadMissingDetailsAsync();
    }

    private void OnStartMirrorClick(object sender, RoutedEventArgs e)
    {
        StartMirror();
    }

    private void OnDeviceDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left ||
            FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null ||
            FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is null)
        {
            return;
        }

        StartMirror();
    }

    private void StartMirror()
    {
        var item = _selectedItem;
        if (item is null || !item.IsUsable)
        {
            return;
        }

        _settings.LastDeviceSerial = item.Serial;
        _app.SaveSettings();
        _app.OpenMirror(item.Serial, item.ModelText);
    }

    private void OnCopySerialClick(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        try
        {
            Clipboard.SetText(_selectedItem.Serial);
            CopySerialButton.Content = "已复制";
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                CopySerialButton.Content = "复制";
            };
            timer.Start();
        }
        catch
        {
            ScanStatusText.Text = "无法写入剪贴板";
        }
    }

    private void OnBannerActionClick(object sender, RoutedEventArgs e)
    {
        if (_bannerActionIsAdb)
        {
            OpenDependencies();
            return;
        }

        _bannerDismissed = false;
        _ = RefreshAsync(userInitiated: true);
    }

    private void OnDependenciesClick(object sender, RoutedEventArgs e)
    {
        OpenDependencies();
    }

    /// <summary>Opens the dependency dialog and switches adb if the download produced a new path.</summary>
    private void OpenDependencies()
    {
        var app = (App)Application.Current;
        app.ShowDependencySetup(this);

        if (!string.Equals(_adb.AdbPath, app.EffectiveAdbPath, StringComparison.OrdinalIgnoreCase))
        {
            UseAdbPath(app.EffectiveAdbPath);
            return;
        }

        UpdateAdbFooter();
        _ = RefreshAsync(userInitiated: true);
    }

    private void OnBannerDismissClick(object sender, RoutedEventArgs e)
    {
        _bannerDismissed = true;
        HideBanner();
    }

    private void OnChooseAdbClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 adb.exe",
            Filter = "adb.exe|adb.exe|可执行文件|*.exe|所有文件|*.*",
            CheckFileExists = true,
        };

        var current = _adb.AdbPath;
        if (File.Exists(current))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(current);
        }
        else
        {
            var sdk = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Android",
                "Sdk",
                "platform-tools");
            if (Directory.Exists(sdk))
            {
                dialog.InitialDirectory = sdk;
            }
        }

        if (dialog.ShowDialog(this) == true)
        {
            ((App)Application.Current).UpdateAdbPath(dialog.FileName, persist: true);
        }
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F3:
                if (_app.ShowSettings(this)?.Saved == true)
                {
                    UpdateMirrorConfig();
                }

                e.Handled = true;
                break;
            case Key.F5:
                _bannerDismissed = false;
                _ = RefreshAsync(userInitiated: true);
                e.Handled = true;
                break;
            case Key.Enter:
                if (_selectedItem is not null)
                {
                    StartMirror();
                    e.Handled = true;
                }

                break;
        }
    }

    private void Dispatch(Action action)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished)
        {
            return;
        }

        try
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, action);
        }
        catch (InvalidOperationException)
        {
            // The window is closing.
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        DetachMonitor(_monitor);
        _ = DisposeMonitorAsync(_monitor);
        _settings.LastDeviceSerial = _selectedItem?.Serial ?? _settings.LastDeviceSerial;
        _app.SaveSettings();
    }
}
