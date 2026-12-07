using Joruvo.Core.Adb;

namespace Joruvo.Core.Tests;

public sealed class AdbWirelessTests
{
    [Fact]
    public void ParsesConnectSuccess()
    {
        var result = AdbOutputParser.ParseConnect("connected to 192.168.1.5:5555\n");

        Assert.True(result.Success);
        Assert.Equal(AdbConnectStatus.Connected, result.Status);
        Assert.Equal("192.168.1.5:5555", result.Endpoint);
    }

    [Fact]
    public void ParsesAlreadyConnected()
    {
        var result = AdbOutputParser.ParseConnect("already connected to 192.168.1.5:5555\n");

        Assert.True(result.Success);
        Assert.Equal(AdbConnectStatus.AlreadyConnected, result.Status);
    }

    [Fact]
    public void ParsesConnectFailureWithLocalizedMessage()
    {
        const string output = "cannot connect to 127.0.0.1:59999: 由于目标计算机积极拒绝，无法连接。 (10061)\n";

        var result = AdbOutputParser.ParseConnect(output);

        Assert.False(result.Success);
        Assert.Equal(AdbConnectStatus.Failed, result.Status);
        Assert.Contains("10061", result.Message);
    }

    [Fact]
    public void ParsesPairSuccessAndFailure()
    {
        var success = AdbOutputParser.ParsePair(
            "Successfully paired to 192.168.1.5:37123 [guid=adb-PKR110-abcdef]\n");

        Assert.True(success.Success);
        Assert.Equal("192.168.1.5:37123", success.Endpoint);

        var failure = AdbOutputParser.ParsePair("Failed: Wrong password\n", exitCode: 1);

        Assert.False(failure.Success);
        Assert.Contains("Wrong password", failure.Message);
    }

    [Fact]
    public void ParsesMdnsServices()
    {
        const string output = """
            List of discovered mdns services
            adb-PKR110-abc	_adb-tls-pairing._tcp.	192.168.112.216:37123
            adb-PKR110-def	_adb-tls-connect._tcp	192.168.112.216:41001
            """;

        var services = AdbOutputParser.ParseMdnsServices(output);

        Assert.Equal(2, services.Count);
        Assert.True(services[0].IsPairing);
        Assert.Equal("192.168.112.216:37123", services[0].Endpoint);
        Assert.True(services[1].IsConnect);
        Assert.Equal("192.168.112.216:41001", services[1].Endpoint);
    }

    [Theory]
    [InlineData("192.168.1.5", 5555, "192.168.1.5:5555")]
    [InlineData("192.168.1.5:5556", 5555, "192.168.1.5:5556")]
    [InlineData("phone.local:5555", 5555, "phone.local:5555")]
    [InlineData("[fe80::1]:5555", 5555, "[fe80::1]:5555")]
    [InlineData("fe80::1", 5555, "[fe80::1]:5555")]
    [InlineData(" 192.168.1.5 ", 5555, "192.168.1.5:5555")]
    public void ParsesWirelessEndpoints(string input, int defaultPort, string expected)
    {
        Assert.True(WirelessEndpoint.TryParse(input, defaultPort, out var endpoint));
        Assert.Equal(expected, endpoint.Address);
    }

    [Theory]
    [InlineData("")]
    [InlineData("192.168.1.5")] // pairing requires an explicit random port
    [InlineData("host:abc")]
    [InlineData("host:70000")]
    [InlineData("a:b:c")]
    [InlineData("http://192.168.1.5:5555")]
    public void RejectsInvalidEndpoints(string input)
    {
        Assert.False(WirelessEndpoint.TryParse(input, 0, out _));
    }

    [Fact]
    public void ClassifiesDeviceTransport()
    {
        Assert.Equal(AdbDeviceKind.Usb, AdbDeviceKinds.Classify("3B1F5GE9B8L7S1GB"));
        Assert.Equal(AdbDeviceKind.Wireless, AdbDeviceKinds.Classify("192.168.1.5:5555"));
        Assert.Equal(AdbDeviceKind.Wireless, AdbDeviceKinds.Classify("[fe80::1]:5555"));
        Assert.Equal(AdbDeviceKind.Wireless, AdbDeviceKinds.Classify("adb-453b2ffe-lQt644._adb-tls-connect._tcp"));
        Assert.Equal(AdbDeviceKind.Wireless, AdbDeviceKinds.Classify("adb-453b2ffe-lQt644._adb-tls-connect._tcp."));
        Assert.Equal(AdbDeviceKind.Wireless, AdbDeviceKinds.Classify("adb-PKR110-abc._adb._tcp"));
        Assert.Equal(AdbDeviceKind.Emulator, AdbDeviceKinds.Classify("emulator-5554"));
    }

    [Fact]
    public void ExtractsMdnsServiceNameAndMatchesEndpoint()
    {
        Assert.False(AdbDeviceKinds.IsMdnsSerial("3B1F5GE9B8L7S1GB"));
        Assert.False(AdbDeviceKinds.IsMdnsSerial("192.168.1.5:5555"));
        Assert.True(AdbDeviceKinds.IsMdnsSerial("adb-453b2ffe-lQt644._adb-tls-connect._tcp"));

        Assert.True(AdbDeviceKinds.TryGetMdnsServiceName("adb-453b2ffe-lQt644._adb-tls-connect._tcp.", out var name));
        Assert.Equal("adb-453b2ffe-lQt644", name);

        MdnsService[] services =
        [
            new("adb-453b2ffe-lQt644", "_adb-tls-pairing._tcp", "192.168.1.5:37123"),
            new("adb-453b2ffe-lQt644", "_adb-tls-connect._tcp", "192.168.1.5:41001"),
            new("adb-other-123", "_adb-tls-connect._tcp", "192.168.1.9:42000"),
        ];

        Assert.Equal(
            "192.168.1.5:41001",
            AdbDeviceKinds.FindMdnsEndpoint("adb-453b2ffe-lQt644._adb-tls-connect._tcp", services));
        Assert.Null(AdbDeviceKinds.FindMdnsEndpoint("192.168.1.5:41001", services));
    }

    [Fact]
    public void ParsesDeviceDetailsWithMarketNameAndOverrides()
    {
        const string output = """
            [ro.product.manufacturer]: [OnePlus]
            [ro.product.model]: [PKR110]
            [ro.vendor.oplus.market.name]: [一加 Ace 5 Pro]
            [ro.build.version.release]: [16]
            [ro.build.version.sdk]: [36]
            Physical size: 1080x2376
            Physical density: 560
            Override size: 1080x2136
            Override density: 480
            """;

        var details = AdbOutputParser.ParseDeviceDetails(output);

        Assert.Equal("OnePlus", details.Manufacturer);
        Assert.Equal("一加 Ace 5 Pro", details.DisplayName);
        Assert.Equal(1080, details.Width);
        Assert.Equal(2136, details.Height);
        Assert.Equal(480, details.Density);
        Assert.Equal("Android 16 · API 36", details.AndroidDescription);
    }

    [Fact]
    public void ParsesWirelessAddressFromIpAddrOutput()
    {
        const string output = """
            1: lo: <LOOPBACK,UP,LOWER_UP> mtu 65536 qdisc noqueue state UNKNOWN group default qlen 1000
                inet 127.0.0.1/8 scope host lo
            29: wlan0: <BROADCAST,MULTICAST,UP,LOWER_UP> mtu 1500 qdisc htb state UP group default qlen 3000
                inet 192.168.112.216/24 brd 192.168.112.255 scope global wlan0
            30: rmnet0: <BROADCAST,MULTICAST,UP,LOWER_UP> mtu 1500 qdisc htb state UP group default qlen 3000
                inet 10.12.34.56/24 scope global rmnet0
            """;

        Assert.Equal("192.168.112.216", AdbOutputParser.ParseWirelessAddress(output));
    }

    [Fact]
    public void ParsesWirelessAddressFromRouteOutput()
    {
        const string output = """
            192.168.112.0/24 dev wlan0 proto kernel scope link src 192.168.112.216
            default via 192.168.112.1 dev wlan0 proto static
            """;

        Assert.Equal("192.168.112.216", AdbOutputParser.ParseWirelessAddress(output));
    }

    [Fact]
    public void IgnoresLoopbackOnlyOutput()
    {
        const string output = """
            1: lo: <LOOPBACK> mtu 65536
                inet 127.0.0.1/8 scope host lo
            """;

        Assert.Null(AdbOutputParser.ParseWirelessAddress(output));
    }

    [Fact]
    public void IgnoresCellularWhenWlanIsOff()
    {
        const string output = """
            30: rmnet0: <BROADCAST,MULTICAST,UP,LOWER_UP> mtu 1500 qdisc htb state UP group default qlen 3000
                inet 10.12.34.56/24 scope global rmnet0
            """;

        Assert.Null(AdbOutputParser.ParseWirelessAddress(output));
    }
}
