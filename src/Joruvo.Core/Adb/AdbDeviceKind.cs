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
    private static readonly string[] MdnsWirelessSuffixes =
    [
        "._adb-tls-connect._tcp",
        "._adb._tcp",
        "._adb-tls-pairing._tcp",
    ];

    /// <summary>
    /// Classify an adb serial. USB serials are opaque strings, while network transports either
    /// contain a host:port pair or use an Android 11+ mDNS service serial (e.g.
    /// <c>adb-xxx._adb-tls-connect._tcp</c>). Emulators are listed separately because they are not phones.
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

        // adb uses "host:port" for TCP/IP transports (IPv6 endpoints are bracketed) and
        // "<instance>._adb-tls-connect._tcp" for mDNS auto-connected wireless debugging devices.
        if (serial.Contains(':', StringComparison.Ordinal) || IsMdnsSerial(serial))
        {
            return AdbDeviceKind.Wireless;
        }

        return AdbDeviceKind.Usb;
    }

    /// <summary>Returns true when <paramref name="serial"/> is an adb mDNS wireless service serial.</summary>
    public static bool IsMdnsSerial(string? serial)
    {
        return TryGetMdnsServiceName(serial, out _);
    }

    /// <summary>
    /// Extracts the mDNS service instance name from an adb wireless mDNS serial
    /// (for example <c>adb-453b2ffe-lQt644</c> from <c>adb-453b2ffe-lQt644._adb-tls-connect._tcp</c>).
    /// </summary>
    public static bool TryGetMdnsServiceName(string? serial, out string serviceName)
    {
        serviceName = string.Empty;
        if (string.IsNullOrWhiteSpace(serial))
        {
            return false;
        }

        var trimmed = serial.Trim().TrimEnd('.');
        foreach (var suffix in MdnsWirelessSuffixes)
        {
            if (trimmed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                var candidate = trimmed[..^suffix.Length];
                if (candidate.Length > 0)
                {
                    serviceName = candidate;
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Finds the advertised host:port endpoint corresponding to an mDNS wireless serial.</summary>
    public static string? FindMdnsEndpoint(string? serial, IReadOnlyList<MdnsService> services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (!TryGetMdnsServiceName(serial, out var serviceName))
        {
            return null;
        }

        foreach (var service in services)
        {
            if (service.IsConnect &&
                string.Equals(service.Name, serviceName, StringComparison.OrdinalIgnoreCase))
            {
                return service.Endpoint;
            }
        }

        foreach (var service in services)
        {
            if (string.Equals(service.Name, serviceName, StringComparison.OrdinalIgnoreCase))
            {
                return service.Endpoint;
            }
        }

        return null;
    }

    public static string Describe(AdbDeviceKind kind) => kind switch
    {
        AdbDeviceKind.Usb => "USB",
        AdbDeviceKind.Wireless => "Wi-Fi",
        AdbDeviceKind.Emulator => "模拟器",
        _ => "未知",
    };
}
