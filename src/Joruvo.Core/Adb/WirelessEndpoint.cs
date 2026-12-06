using System.Globalization;
using System.Net;

namespace Joruvo.Core.Adb;

/// <summary>
/// A normalized adb TCP/IP endpoint (<c>host:port</c>). Hostnames are accepted; IPv6 literals are
/// formatted with brackets so the value can be passed straight back to <c>adb connect</c>.
/// </summary>
public readonly record struct WirelessEndpoint
{
    public WirelessEndpoint(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("Host is required.", nameof(host));
        }

        if (port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be in [1, 65535].");
        }

        Host = host.Trim();
        Port = port;
    }

    public string Host { get; }

    public int Port { get; }

    public bool IsIPv6 => IPAddress.TryParse(Host, out var address) && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;

    /// <summary>Canonical form accepted by adb: <c>192.168.1.5:5555</c> or <c>[fe80::1]:5555</c>.</summary>
    public string Address => IsIPv6 ? $"[{Host}]:{Port.ToString(CultureInfo.InvariantCulture)}" : $"{Host}:{Port.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// Parse an endpoint. <paramref name="defaultPort"/> is used when the text has no port; pass 0
    /// to require an explicit port (as with the random port shown by Android's pairing dialog).
    /// </summary>
    public static bool TryParse(string? text, int defaultPort, out WirelessEndpoint endpoint)
    {
        endpoint = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var value = text.Trim();
        if (value.StartsWith("adb://", StringComparison.OrdinalIgnoreCase))
        {
            value = value["adb://".Length..];
        }

        string host;
        string? portText = null;

        if (value.StartsWith('['))
        {
            var close = value.IndexOf(']');
            if (close <= 1)
            {
                return false;
            }

            host = value[1..close];
            var rest = value[(close + 1)..];
            if (rest.Length > 0)
            {
                if (!rest.StartsWith(':'))
                {
                    return false;
                }

                portText = rest[1..];
            }
        }
        else
        {
            var colonCount = value.Count(c => c == ':');
            switch (colonCount)
            {
                case 0:
                    host = value;
                    break;
                case 1:
                    var colon = value.IndexOf(':');
                    host = value[..colon];
                    portText = value[(colon + 1)..];
                    break;
                default:
                    // Bare IPv6 literal without a port; a port must be bracketed for disambiguation.
                    if (!IPAddress.TryParse(value, out var address) ||
                        address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
                    {
                        return false;
                    }

                    host = value;
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(host) || host.Any(char.IsWhiteSpace) || host.Contains('/') || host.Contains('\\'))
        {
            return false;
        }

        int port;
        if (portText is not null)
        {
            if (!int.TryParse(portText, NumberStyles.None, CultureInfo.InvariantCulture, out port) ||
                port is < 1 or > 65535)
            {
                return false;
            }
        }
        else
        {
            if (defaultPort is < 1 or > 65535)
            {
                return false;
            }

            port = defaultPort;
        }

        endpoint = new WirelessEndpoint(host, port);
        return true;
    }

    public override string ToString() => Address;
}
