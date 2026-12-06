using System.Globalization;
using System.Net;

namespace Joruvo.Core.Adb;

public static class AdbOutputParser
{
    public static IReadOnlyList<AdbDevice> ParseDevices(string output)
    {
        var devices = new List<AdbDevice>();
        var inList = false;

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (!inList)
            {
                if (line.StartsWith("List of devices attached", StringComparison.OrdinalIgnoreCase))
                {
                    inList = true;
                }

                continue;
            }

            if (line.StartsWith('*') ||
                line.StartsWith("adb server", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith("daemon ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            var serial = parts[0];
            var stateText = parts[1];
            AdbDeviceState state;

            if (string.Equals(stateText, "no", StringComparison.OrdinalIgnoreCase) &&
                parts.Length > 2 &&
                parts[2].StartsWith("permissions", StringComparison.OrdinalIgnoreCase))
            {
                state = AdbDeviceState.NoPermissions;
            }
            else if (!TryParseState(stateText, out state))
            {
                continue;
            }

            string? model = null;
            string? product = null;
            string? device = null;
            int? transportId = null;

            for (var i = 2; i < parts.Length; i++)
            {
                var token = parts[i];
                var colon = token.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                var key = token[..colon];
                var value = token[(colon + 1)..];
                switch (key)
                {
                    case "model":
                        model = value;
                        break;
                    case "product":
                        product = value;
                        break;
                    case "device":
                        device = value;
                        break;
                    case "transport_id" when int.TryParse(value, out var id):
                        transportId = id;
                        break;
                }
            }

            devices.Add(new AdbDevice(serial, state, model, product, device, transportId));
        }

        return devices;
    }

    /// <summary>Parse the combined output of <c>adb connect</c>.</summary>
    public static AdbConnectResult ParseConnect(string output, int exitCode = 0)
    {
        var lines = GetMeaningfulLines(output);

        foreach (var line in lines)
        {
            if (TryExtractAfter(line, "already connected to", out var already))
            {
                return new AdbConnectResult(AdbConnectStatus.AlreadyConnected, line, already);
            }

            if (TryExtractAfter(line, "connected to", out var connected))
            {
                return new AdbConnectResult(AdbConnectStatus.Connected, line, connected);
            }

            if (ContainsFailure(line))
            {
                return new AdbConnectResult(AdbConnectStatus.Failed, line);
            }
        }

        var message = lines.FirstOrDefault() ?? (exitCode == 0 ? "adb connect 未返回结果" : $"adb connect 失败（退出码 {exitCode}）");
        return new AdbConnectResult(
            exitCode == 0 ? AdbConnectStatus.Unknown : AdbConnectStatus.Failed,
            message);
    }

    /// <summary>Parse the combined output of <c>adb pair</c>.</summary>
    public static AdbPairResult ParsePair(string output, int exitCode = 0)
    {
        var lines = GetMeaningfulLines(output);

        foreach (var line in lines)
        {
            if (TryExtractAfter(line, "successfully paired to", out var endpoint))
            {
                return new AdbPairResult(true, line, endpoint);
            }
        }

        var failure = lines.FirstOrDefault(line => ContainsFailure(line) || line.StartsWith("failed", StringComparison.OrdinalIgnoreCase));
        var message = failure ?? lines.FirstOrDefault() ?? $"adb pair 失败（退出码 {exitCode}）";
        return new AdbPairResult(false, message);
    }

    /// <summary>
    /// Parse <c>adb mdns services</c>. Lines are expected to contain the service name, the service
    /// type (<c>_adb-tls-pairing._tcp</c> / <c>_adb-tls-connect._tcp</c>) and a host:port endpoint.
    /// </summary>
    public static IReadOnlyList<MdnsService> ParseMdnsServices(string output)
    {
        var services = new List<MdnsService>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r').Trim();
            if (line.Length == 0 ||
                line.StartsWith("List of", StringComparison.OrdinalIgnoreCase) ||
                line.StartsWith('*'))
            {
                continue;
            }

            var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2)
            {
                continue;
            }

            string? type = null;
            string? endpoint = null;
            var nameParts = new List<string>();

            foreach (var token in tokens)
            {
                if (type is null &&
                    (token.Contains("_adb-tls-pairing._tcp", StringComparison.OrdinalIgnoreCase) ||
                     token.Contains("_adb-tls-connect._tcp", StringComparison.OrdinalIgnoreCase)))
                {
                    type = token.TrimEnd('.');
                    continue;
                }

                if (endpoint is null && WirelessEndpoint.TryParse(token, 0, out var parsed))
                {
                    endpoint = parsed.Address;
                    continue;
                }

                nameParts.Add(token);
            }

            if (type is null || endpoint is null)
            {
                continue;
            }

            var name = nameParts.Count == 0 ? type : string.Join(' ', nameParts);
            if (seen.Add(type + "|" + endpoint))
            {
                services.Add(new MdnsService(name, type, endpoint));
            }
        }

        return services;
    }

    /// <summary>Parse <c>getprop</c> plus <c>wm size</c> / <c>wm density</c> output.</summary>
    public static AdbDeviceDetails ParseDeviceDetails(string output)
    {
        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int? physicalWidth = null;
        int? physicalHeight = null;
        int? overrideWidth = null;
        int? overrideHeight = null;
        int? physicalDensity = null;
        int? overrideDensity = null;

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (TryParseProperty(line, out var key, out var value))
            {
                properties[key] = value;
                continue;
            }

            if (line.StartsWith("Physical size:", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseSize(line["Physical size:".Length..], out var width, out var height))
                {
                    physicalWidth = width;
                    physicalHeight = height;
                }

                continue;
            }

            if (line.StartsWith("Override size:", StringComparison.OrdinalIgnoreCase))
            {
                if (TryParseSize(line["Override size:".Length..], out var width, out var height))
                {
                    overrideWidth = width;
                    overrideHeight = height;
                }

                continue;
            }

            if (line.StartsWith("Physical density:", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(line["Physical density:".Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var density))
                {
                    physicalDensity = density;
                }

                continue;
            }

            if (line.StartsWith("Override density:", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(line["Override density:".Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var density))
                {
                    overrideDensity = density;
                }
            }
        }

        var marketName = FirstProperty(
            properties,
            "ro.vendor.oplus.market.name",
            "ro.oppo.market.name",
            "ro.product.marketname",
            "ro.vendor.product.name",
            "ro.product.oplus.market.name",
            "ro.config.market_name");

        var model = FirstProperty(properties, "ro.product.model", "ro.product.vendor.model", "ro.product.name");
        var manufacturer = FirstProperty(properties, "ro.product.manufacturer", "ro.product.vendor.manufacturer");

        var sdk = FirstProperty(properties, "ro.build.version.sdk") is { } sdkText &&
                  int.TryParse(sdkText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sdkValue)
            ? sdkValue
            : (int?)null;

        return new AdbDeviceDetails(
            Manufacturer: manufacturer,
            MarketName: marketName,
            Model: model,
            AndroidVersion: FirstProperty(properties, "ro.build.version.release"),
            Sdk: sdk,
            Width: overrideWidth ?? physicalWidth,
            Height: overrideHeight ?? physicalHeight,
            Density: overrideDensity ?? physicalDensity);
    }

    /// <summary>
    /// Extract the phone's Wi-Fi IPv4 address from <c>ip addr</c> / <c>ip route</c> output.
    /// Prefers a wlan interface, ignores loopback.
    /// </summary>
    public static string? ParseWirelessAddress(string output)
    {
        string? wlanAddress = null;
        var onWlanInterface = false;

        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r').Trim();
            if (line.Length == 0)
            {
                continue;
            }

            // e.g. "29: wlan0: <BROADCAST,...>" or "2: eth0: ..."
            var interfaceLine = line.TrimStart();
            if (interfaceLine.Length > 0 && char.IsDigit(interfaceLine[0]) && interfaceLine.Contains(':'))
            {
                var colon = interfaceLine.IndexOf(':');
                var name = interfaceLine[(colon + 1)..].TrimStart();
                var secondColon = name.IndexOf(':');
                if (secondColon > 0)
                {
                    name = name[..secondColon];
                }

                onWlanInterface = name.StartsWith("wlan", StringComparison.OrdinalIgnoreCase);
            }

            var address = ExtractAddressAfter(line, "inet ") ?? ExtractAddressAfter(line, " src ");
            if (address is null)
            {
                continue;
            }

            if (onWlanInterface || line.Contains("wlan", StringComparison.OrdinalIgnoreCase))
            {
                wlanAddress ??= address;
            }
        }

        return wlanAddress;
    }

    private static string? ExtractAddressAfter(string line, string token)
    {
        var index = line.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            return null;
        }

        var rest = line[(index + token.Length)..].TrimStart();
        var end = rest.IndexOfAny([' ', '/', '\t']);
        var candidate = end < 0 ? rest : rest[..end];
        return IPAddress.TryParse(candidate, out var address) &&
               address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork &&
               !IPAddress.IsLoopback(address)
            ? address.ToString()
            : null;
    }

    private static bool TryParseProperty(string line, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;
        if (!line.StartsWith('['))
        {
            return false;
        }

        var separator = line.IndexOf("]: [", StringComparison.Ordinal);
        if (separator <= 1 || !line.EndsWith(']'))
        {
            return false;
        }

        key = line[1..separator].Trim();
        value = line[(separator + 4)..^1].Trim();
        return key.Length > 0;
    }

    private static bool TryParseSize(string text, out int width, out int height)
    {
        width = 0;
        height = 0;
        var parts = text.Trim().Split('x', 'X');
        return parts.Length == 2 &&
               int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out width) &&
               int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out height) &&
               width > 0 &&
               height > 0;
    }

    private static string? FirstProperty(IReadOnlyDictionary<string, string> properties, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (properties.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static List<string> GetMeaningfulLines(string output)
    {
        return output.Split('\n')
            .Select(line => line.TrimEnd('\r').Trim())
            .Where(line => line.Length > 0 &&
                           !line.StartsWith('*') &&
                           !line.StartsWith("daemon ", StringComparison.OrdinalIgnoreCase) &&
                           !line.StartsWith("adb server", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static bool ContainsFailure(string line)
    {
        return line.Contains("failed to", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("cannot connect", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("unable to connect", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("failed to authenticate", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ||
               line.Contains("wrong password", StringComparison.OrdinalIgnoreCase) ||
               line.StartsWith("error:", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryExtractAfter(string line, string phrase, out string value)
    {
        var index = line.IndexOf(phrase, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
        {
            value = string.Empty;
            return false;
        }

        value = line[(index + phrase.Length)..].Trim();
        var end = value.IndexOfAny([' ', '\t']);
        if (end > 0)
        {
            value = value[..end];
        }

        return value.Length > 0;
    }

    private static bool TryParseState(string text, out AdbDeviceState state)
    {
        switch (text.ToLowerInvariant())
        {
            case "device":
                state = AdbDeviceState.Device;
                return true;
            case "offline":
                state = AdbDeviceState.Offline;
                return true;
            case "unauthorized":
                state = AdbDeviceState.Unauthorized;
                return true;
            case "no":
                state = AdbDeviceState.NoPermissions;
                return true;
            default:
                state = AdbDeviceState.Unknown;
                return false;
        }
    }
}
