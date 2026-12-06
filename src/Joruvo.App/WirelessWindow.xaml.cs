using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Joruvo.App.Interop;
using Joruvo.Core.Adb;

namespace Joruvo.App;

public partial class WirelessWindow : Window
{
    private readonly AdbClient _adb;
    private readonly AppSettings _settings;
    private readonly AdbDevice? _usbDevice;
    private readonly ObservableCollection<WirelessSuggestion> _connectSuggestions = [];
    private readonly ObservableCollection<WirelessSuggestion> _pairSuggestions = [];

    private bool _tabReady;
    private bool _loaded;
    private bool _busy;
    private bool _closed;
    private bool _mdnsRefreshing;
    private bool _fadePlayed;
    private string? _usbIp;
    private DateTime _lastMdnsRefresh = DateTime.MinValue;

    public WirelessWindow(AdbClient adb, AppSettings settings, AdbDevice? usbDevice)
    {
        InitializeComponent();
        _adb = adb;
        _settings = settings;
        _usbDevice = usbDevice;

        ConnectSuggestions.ItemsSource = _connectSuggestions;
        PairSuggestions.ItemsSource = _pairSuggestions;

        ConnectAddress.Text = settings.LastWirelessAddress ?? string.Empty;
        UsbPort.Text = "5555";
        UsbDeviceText.Text = usbDevice?.Model ?? "USB 设备";
        UsbSerialText.Text = usbDevice?.Serial ?? string.Empty;

        if (usbDevice is null)
        {
            UsbPanelContent.Visibility = Visibility.Collapsed;
            UsbNoDevicePanel.Visibility = Visibility.Visible;
        }

        _tabReady = true;
        if (usbDevice is not null)
        {
            UsbTab.IsChecked = true;
        }
        else
        {
            ConnectTab.IsChecked = true;
        }
    }

    public string? ConnectedEndpoint { get; private set; }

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

        _ = RefreshMdnsAsync();
        if (_usbDevice is not null)
        {
            _ = LoadUsbAddressAsync();
        }
    }

    private void OnTabChecked(object sender, RoutedEventArgs e)
    {
        if (!_tabReady || sender is not RadioButton { Tag: string tag })
        {
            return;
        }

        SelectTab(tag);
    }

    private void SelectTab(string tag)
    {
        ConnectPanel.Visibility = tag == "connect" ? Visibility.Visible : Visibility.Collapsed;
        PairPanel.Visibility = tag == "pair" ? Visibility.Visible : Visibility.Collapsed;
        UsbPanel.Visibility = tag == "usb" ? Visibility.Visible : Visibility.Collapsed;

        if (!_loaded)
        {
            return;
        }

        if (tag == "connect" && DateTime.UtcNow - _lastMdnsRefresh > TimeSpan.FromSeconds(5))
        {
            _ = RefreshMdnsAsync();
        }

        if (tag == "usb" && _usbDevice is not null && _usbIp is null)
        {
            _ = LoadUsbAddressAsync();
        }
    }

    private async Task RefreshMdnsAsync()
    {
        if (_busy || _mdnsRefreshing)
        {
            return;
        }

        _mdnsRefreshing = true;
        MdnsRefreshButton.IsEnabled = false;
        MdnsStatusText.Text = "正在通过 mDNS 发现服务…";
        try
        {
            var services = await _adb.GetMdnsServicesAsync().ConfigureAwait(true);
            _connectSuggestions.Clear();
            _pairSuggestions.Clear();

            foreach (var service in services)
            {
                var suggestion = new WirelessSuggestion(service.Endpoint, service.Name, service.ServiceType);
                if (service.IsConnect)
                {
                    _connectSuggestions.Add(suggestion);
                }
                else if (service.IsPairing)
                {
                    _pairSuggestions.Add(suggestion);
                }
            }

            ConnectDiscoveryEmpty.Visibility = _connectSuggestions.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            PairDiscoveryEmpty.Visibility = _pairSuggestions.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            MdnsStatusText.Text = services.Count == 0
                ? "mDNS 未发现服务。"
                : $"发现 {services.Count} 个服务。";

            if (_pairSuggestions.Count > 0 && string.IsNullOrWhiteSpace(PairAddress.Text))
            {
                PairAddress.Text = _pairSuggestions[0].Endpoint;
            }
        }
        catch (Exception ex)
        {
            MdnsStatusText.Text = "mDNS 发现不可用：" + ShortMessage(ex.Message);
            ConnectDiscoveryEmpty.Visibility = Visibility.Visible;
            PairDiscoveryEmpty.Visibility = Visibility.Visible;
        }
        finally
        {
            _lastMdnsRefresh = DateTime.UtcNow;
            _mdnsRefreshing = false;
            MdnsRefreshButton.IsEnabled = !_busy;
        }
    }

    private async Task LoadUsbAddressAsync()
    {
        if (_usbDevice is null)
        {
            return;
        }

        UsbIpText.Text = "正在获取…";
        UsbIpText.Foreground = (Brush)FindResource("MutedBrush");
        try
        {
            var address = await _adb.GetWirelessAddressAsync(_usbDevice.Serial).ConfigureAwait(true);
            if (_closed)
            {
                return;
            }

            _usbIp = address;
            UsbIpText.Text = address ?? "未连接 Wi-Fi";
            UsbIpText.Foreground = address is null
                ? (Brush)FindResource("WarningBrush")
                : (Brush)FindResource("TextBrush");
        }
        catch (Exception ex)
        {
            if (_closed)
            {
                return;
            }

            _usbIp = null;
            UsbIpText.Text = "读取失败";
            UsbIpText.Foreground = (Brush)FindResource("DangerBrush");
            ShowResult(false, "无法读取手机 Wi-Fi 地址：" + ShortMessage(ex.Message));
        }
    }

    private async void OnConnectClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (!WirelessEndpoint.TryParse(ConnectAddress.Text, 5555, out var endpoint))
        {
            ShowResult(false, "请输入有效的 IP 和端口，例如 192.168.1.5:5555。");
            ConnectAddress.Focus();
            return;
        }

        SetBusy(true, $"正在连接 {endpoint.Address}…");
        try
        {
            var result = await _adb.ConnectAsync(endpoint.Address).ConfigureAwait(true);
            if (_closed)
            {
                return;
            }

            if (!result.Success)
            {
                ShowResult(false, FriendlyConnectMessage(result.Message));
                return;
            }

            Finish(endpoint.Address);
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                ShowResult(false, AdbErrorInfo.Describe(ex).Detail);
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void OnPairClick(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        if (!WirelessEndpoint.TryParse(PairAddress.Text, 0, out var endpoint))
        {
            ShowResult(false, "请输入手机显示的配对地址（IP 和端口，例如 192.168.1.5:37123）。");
            PairAddress.Focus();
            return;
        }

        var code = PairCode.Text.Trim();
        if (code.Length != 6 || !code.All(char.IsDigit))
        {
            ShowResult(false, "请输入手机上显示的 6 位配对码。");
            PairCode.Focus();
            return;
        }

        SetBusy(true, $"正在与 {endpoint.Address} 配对…");
        try
        {
            var result = await _adb.PairAsync(endpoint.Address, code).ConfigureAwait(true);
            if (_closed)
            {
                return;
            }

            if (!result.Success)
            {
                ShowResult(false, FriendlyPairMessage(result.Message));
                return;
            }

            ShowResult(true, "配对成功，正在等待设备自动连接…");
            var connected = await TryAutoConnectAsync(endpoint.Host).ConfigureAwait(true);
            if (_closed)
            {
                return;
            }

            if (connected is not null)
            {
                Finish(connected);
                return;
            }

            ShowResult(true, "配对成功。请在手机的“无线调试”页面查看 IP 和端口，然后到“连接”页输入。");
            ConnectTab.IsChecked = true;
            ConnectAddress.Text = endpoint.Host + ":";
            ConnectAddress.Focus();
            ConnectAddress.CaretIndex = ConnectAddress.Text.Length;
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                ShowResult(false, AdbErrorInfo.Describe(ex).Detail);
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task<string?> TryAutoConnectAsync(string host)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await Task.Delay(attempt == 0 ? 600 : 900).ConfigureAwait(true);
            if (_closed)
            {
                return null;
            }

            try
            {
                var devices = await _adb.GetDevicesAsync().ConfigureAwait(true);
                var connected = devices.FirstOrDefault(device =>
                    device.IsUsable &&
                    device.IsWireless &&
                    HostMatches(device.Serial, host));
                if (connected is not null)
                {
                    return connected.Serial;
                }

                if (attempt >= 1)
                {
                    var services = await _adb.GetMdnsServicesAsync().ConfigureAwait(true);
                    var service = services.FirstOrDefault(candidate =>
                        candidate.IsConnect && HostMatches(candidate.Endpoint, host));
                    if (service is not null)
                    {
                        var result = await _adb.ConnectAsync(service.Endpoint).ConfigureAwait(true);
                        if (result.Success)
                        {
                            return service.Endpoint;
                        }
                    }
                }
            }
            catch
            {
                // Pairing succeeded; auto-connect discovery is best effort.
            }
        }

        return null;
    }

    private async void OnUsbConnectClick(object sender, RoutedEventArgs e)
    {
        if (_busy || _usbDevice is null)
        {
            return;
        }

        if (!int.TryParse(UsbPort.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            ShowResult(false, "端口需在 1–65535 之间。");
            UsbPort.Focus();
            return;
        }

        if (_usbIp is null)
        {
            await LoadUsbAddressAsync().ConfigureAwait(true);
        }

        if (_closed)
        {
            return;
        }

        if (_usbIp is null)
        {
            ShowResult(false, "未获取到手机 Wi-Fi 地址。请先让手机连接 Wi-Fi，再重试。");
            return;
        }

        var endpoint = new WirelessEndpoint(_usbIp, port).Address;
        SetBusy(true, $"正在切换 adbd 到 TCP 模式（端口 {port}）…");
        try
        {
            await _adb.TcpIpAsync(_usbDevice.Serial, port).ConfigureAwait(true);
            if (_closed)
            {
                return;
            }

            ShowResult(null, "已切换到 TCP 模式，正在等待设备重新上线并自动连接…");
            var connected = await ConnectWithRetryAsync(endpoint, attempts: 6, delayMs: 900).ConfigureAwait(true);
            if (_closed)
            {
                return;
            }

            if (!connected)
            {
                ShowResult(false, $"自动连接失败。请等待几秒后到“连接”页手动输入 {endpoint}。");
                ConnectTab.IsChecked = true;
                ConnectAddress.Text = endpoint;
                return;
            }

            Finish(endpoint);
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                ShowResult(false, AdbErrorInfo.Describe(ex).Detail);
            }
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task<bool> ConnectWithRetryAsync(string endpoint, int attempts, int delayMs)
    {
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (_closed)
            {
                return false;
            }

            try
            {
                var result = await _adb.ConnectAsync(endpoint).ConfigureAwait(true);
                if (result.Success)
                {
                    return true;
                }
            }
            catch
            {
                // adbd may still be restarting; retry.
            }

            if (attempt < attempts - 1)
            {
                await Task.Delay(delayMs).ConfigureAwait(true);
            }
        }

        return false;
    }

    private void Finish(string endpoint)
    {
        ConnectedEndpoint = endpoint;
        _settings.LastWirelessAddress = endpoint;
        _settings.Save();
        DialogResult = true;
    }

    private void OnUseConnectSuggestion(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WirelessSuggestion suggestion })
        {
            ConnectAddress.Text = suggestion.Endpoint;
            ConnectButton.Focus();
        }
    }

    private void OnUsePairSuggestion(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WirelessSuggestion suggestion })
        {
            PairAddress.Text = suggestion.Endpoint;
            PairCode.Focus();
        }
    }

    private void OnMdnsRefreshClick(object sender, RoutedEventArgs e)
    {
        _ = RefreshMdnsAsync();
    }

    private void OnConnectAddressKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_busy)
        {
            OnConnectClick(sender, e);
            e.Handled = true;
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void SetBusy(bool busy, string? message = null)
    {
        if (_closed)
        {
            return;
        }

        _busy = busy;
        ConnectButton.IsEnabled = !busy;
        PairButton.IsEnabled = !busy;
        UsbConnectButton.IsEnabled = !busy && _usbDevice is not null;
        MdnsRefreshButton.IsEnabled = !busy && !_mdnsRefreshing;
        ConnectAddress.IsEnabled = !busy;
        PairAddress.IsEnabled = !busy;
        PairCode.IsEnabled = !busy;
        UsbPort.IsEnabled = !busy;

        if (busy && message is not null)
        {
            ShowResult(null, message);
        }
    }

    private void ShowResult(bool? success, string message)
    {
        if (_closed)
        {
            return;
        }

        ResultBorder.Visibility = Visibility.Visible;
        ResultText.Text = message;

        if (success == true)
        {
            ResultBorder.Background = (Brush)FindResource("AccentSoftBrush");
            ResultBorder.BorderBrush = (Brush)FindResource("AccentBorderBrush");
            ResultText.Foreground = (Brush)FindResource("AccentBrush");
        }
        else if (success == false)
        {
            ResultBorder.Background = (Brush)FindResource("DangerSoftBrush");
            ResultBorder.BorderBrush = (Brush)FindResource("DangerBorderBrush");
            ResultText.Foreground = (Brush)FindResource("DangerBrush");
        }
        else
        {
            ResultBorder.Background = (Brush)FindResource("InfoSoftBrush");
            ResultBorder.BorderBrush = (Brush)FindResource("BorderStrongBrush");
            ResultText.Foreground = (Brush)FindResource("InfoBrush");
        }
    }

    private static bool HostMatches(string addressOrSerial, string host)
    {
        return WirelessEndpoint.TryParse(addressOrSerial, 5555, out var endpoint) &&
               string.Equals(endpoint.Host, host, StringComparison.OrdinalIgnoreCase);
    }

    private static string FriendlyConnectMessage(string message)
    {
        if (message.Contains("refused", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("无法连接", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("cannot connect", StringComparison.OrdinalIgnoreCase))
        {
            return "连接失败：请确认手机与电脑在同一 Wi-Fi、无线调试已开启，并且端口正确。";
        }

        if (message.Contains("failed to authenticate", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("unauthorized", StringComparison.OrdinalIgnoreCase))
        {
            return "连接被拒绝：请重新配对设备，或在手机上撤销授权后重试。";
        }

        return "连接失败：" + message;
    }

    private static string FriendlyPairMessage(string message)
    {
        if (message.Contains("wrong password", StringComparison.OrdinalIgnoreCase))
        {
            return "配对码错误，请重新查看手机上的 6 位数字。";
        }

        if (message.Contains("unable to start pairing client", StringComparison.OrdinalIgnoreCase))
        {
            return "配对服务启动失败：请让手机保持“使用配对码配对设备”页面打开，确认地址和端口后重试。";
        }

        if (message.Contains("unable to connect", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("cannot connect", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("refused", StringComparison.OrdinalIgnoreCase))
        {
            return "无法连接配对端口：请让手机保持“使用配对码配对设备”页面打开，并确认两者在同一 Wi-Fi。";
        }

        return "配对失败：" + message;
    }

    private static string ShortMessage(string message)
    {
        var singleLine = message.ReplaceLineEndings(" ").Trim();
        return singleLine.Length <= 180 ? singleLine : singleLine[..177] + "…";
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
    }
}
