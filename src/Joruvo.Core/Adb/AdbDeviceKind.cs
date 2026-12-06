namespace Joruvo.Core.Adb;

/// <summary>How a device serial is reached.</summary>
public enum AdbDeviceKind
{
    Usb,
    Wireless,
    Emulator,
    Unknown,
}

public static class AdbDeviceKinds
{
    /// <summary>
    /// Classify an adb serial. USB serials are opaque strings, while network transports always
    /// contain a host:port pair. Emulators are listed separately because they are not phones.
    /// </summary>
    public static AdbDeviceKind Classify(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial))
        {
            return AdbDeviceKind.Unknown;
        }

        if (serial.StartsWith("emulator-", StringComparison.OrdinalIgnoreCase))
        {
            return AdbDeviceKind.Emulator;
        }

        // adb uses "host:port" for a TCP/IP transport (IPv6 endpoints are bracketed).
        return serial.Contains(':', StringComparison.Ordinal) ? AdbDeviceKind.Wireless : AdbDeviceKind.Usb;
    }

    public static string Describe(AdbDeviceKind kind) => kind switch
    {
        AdbDeviceKind.Usb => "USB",
        AdbDeviceKind.Wireless => "Wi-Fi",
        AdbDeviceKind.Emulator => "模拟器",
        _ => "未知",
    };
}
