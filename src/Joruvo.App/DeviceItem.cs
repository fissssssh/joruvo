using System.ComponentModel;
using System.Windows.Media;
using Joruvo.Core.Adb;

namespace Joruvo.App;

/// <summary>Row/card model for the device manager; all properties are binding friendly.</summary>
public sealed class DeviceItem : INotifyPropertyChanged
{
    private static readonly Brush UsbForeground = Frozen(0x7D, 0xD3, 0xFC);
    private static readonly Brush UsbBackground = Frozen(0x0E, 0x2A, 0x3F);
    private static readonly Brush WirelessForeground = Frozen(0x86, 0xEF, 0xAC);
    private static readonly Brush WirelessBackground = Frozen(0x10, 0x2A, 0x1D);
    private static readonly Brush EmulatorForeground = Frozen(0xD8, 0xB4, 0xFE);
    private static readonly Brush EmulatorBackground = Frozen(0x24, 0x16, 0x33);
    private static readonly Brush NeutralForeground = Frozen(0xCB, 0xD5, 0xE1);
    private static readonly Brush NeutralBackground = Frozen(0x1E, 0x29, 0x3B);

    private static readonly Brush Ready = Frozen(0x4A, 0xDE, 0x80);
    private static readonly Brush ReadyBackground = Frozen(0x10, 0x2A, 0x1D);
    private static readonly Brush Warning = Frozen(0xFB, 0xBF, 0x24);
    private static readonly Brush WarningBackground = Frozen(0x33, 0x24, 0x0B);
    private static readonly Brush Danger = Frozen(0xF8, 0x71, 0x71);
    private static readonly Brush DangerBackground = Frozen(0x33, 0x15, 0x19);
    private static readonly Brush Idle = Frozen(0x94, 0xA3, 0xB8);
    private static readonly Brush IdleBackground = Frozen(0x1E, 0x29, 0x3B);

    private AdbDeviceDetails? _details;

    public DeviceItem(AdbDevice device)
    {
        Device = device;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public AdbDevice Device { get; private set; }

    public string Serial => Device.Serial;

    public bool IsUsable => Device.IsUsable;

    public bool IsWireless => Device.IsWireless;

    public string ModelText
    {
        get
        {
            var name = _details?.DisplayName;
            if (!string.IsNullOrWhiteSpace(name))
            {
                return name;
            }

            return string.IsNullOrWhiteSpace(Device.Model) ? "Android 设备" : Device.Model;
        }
    }

    public string SerialText => Device.Serial;

    public string KindText => AdbDeviceKinds.Describe(Device.Kind);

    public string StateText => Device.State switch
    {
        AdbDeviceState.Device => "已连接",
        AdbDeviceState.Unauthorized => "待授权",
        AdbDeviceState.Offline => "离线",
        AdbDeviceState.NoPermissions => "无权限",
        _ => "未知",
    };

    public string DetailLine
    {
        get
        {
            if (!IsUsable)
            {
                return StateText + " · " + AdbErrorInfo.DescribeDevice(Device).Title;
            }

            if (_details is null)
            {
                return "正在读取设备信息…";
            }

            if (ReferenceEquals(_details, AdbDeviceDetails.Empty))
            {
                return "已连接 · 设备信息暂不可用";
            }

            var parts = new List<string>(3);
            if (_details.AndroidDescription is { } android)
            {
                parts.Add(android);
            }

            if (_details.Resolution is { } resolution)
            {
                parts.Add(resolution);
            }

            if (_details.Density is { } density)
            {
                parts.Add($"{density} dpi");
            }

            return parts.Count == 0 ? "已连接" : string.Join(" · ", parts);
        }
    }

    public Brush KindForeground => Device.Kind switch
    {
        AdbDeviceKind.Usb => UsbForeground,
        AdbDeviceKind.Wireless => WirelessForeground,
        AdbDeviceKind.Emulator => EmulatorForeground,
        _ => NeutralForeground,
    };

    public Brush KindBackground => Device.Kind switch
    {
        AdbDeviceKind.Usb => UsbBackground,
        AdbDeviceKind.Wireless => WirelessBackground,
        AdbDeviceKind.Emulator => EmulatorBackground,
        _ => NeutralBackground,
    };

    public Brush StatusForeground => Device.State switch
    {
        AdbDeviceState.Device => Ready,
        AdbDeviceState.Unauthorized or AdbDeviceState.NoPermissions => Warning,
        AdbDeviceState.Offline => Danger,
        _ => Idle,
    };

    public Brush StatusBackground => Device.State switch
    {
        AdbDeviceState.Device => ReadyBackground,
        AdbDeviceState.Unauthorized or AdbDeviceState.NoPermissions => WarningBackground,
        AdbDeviceState.Offline => DangerBackground,
        _ => IdleBackground,
    };

    public AdbDeviceDetails? Details => _details;

    public bool DetailsUnavailable => ReferenceEquals(_details, AdbDeviceDetails.Empty);

    public void Update(AdbDevice device)
    {
        if (Device == device)
        {
            return;
        }

        Device = device;
        NotifyAll();
    }

    public void UpdateDetails(AdbDeviceDetails? details)
    {
        if (Equals(_details, details))
        {
            return;
        }

        _details = details;
        NotifyAll();
    }

    private void NotifyAll()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private static Brush Frozen(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
