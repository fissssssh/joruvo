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
    /// Classify an adb serial. USB serials are opaque strings; network transports either contain a
    /// host:port pair or use the mDNS instance name adb reports for wireless debugging. Emulators are
    /// listed separately because they are not phones.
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
        if (serial.Contains(':', StringComparison.Ordinal))
        {
            return AdbDeviceKind.Wireless;
        }

        // Wireless debugging paired over mDNS is listed without a host:port, for example
        // "adb-453b2ffe-lQt644._adb-tls-connect._tcp" (the trailing dot is optional).
        return serial.Contains("_adb-tls-", StringComparison.OrdinalIgnoreCase) &&
               serial.Contains("_tcp", StringComparison.OrdinalIgnoreCase)
            ? AdbDeviceKind.Wireless
            : AdbDeviceKind.Usb;
    }

    public static string Describe(AdbDeviceKind kind) => kind switch
    {
        AdbDeviceKind.Usb => "USB",
        AdbDeviceKind.Wireless => "Wi-Fi",
        AdbDeviceKind.Emulator => "模拟器",
        _ => "未知",
    };
}
