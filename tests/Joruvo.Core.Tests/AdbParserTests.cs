using Joruvo.Core.Adb;

namespace Joruvo.Core.Tests;

public sealed class AdbParserTests
{
    [Fact]
    public void ParsesDevicesWithStateAndModel()
    {
        const string output = """
            List of devices attached
            emulator-5554	device product:sdk_gphone64_x86_64 model:Pixel_7 device:emu64xa transport_id:1
            R58M12345	unauthorized usb:1-1
            192.168.1.5:5555	offline
            """;

        var devices = AdbOutputParser.ParseDevices(output);

        Assert.Equal(3, devices.Count);
        Assert.Equal("emulator-5554", devices[0].Serial);
        Assert.Equal(AdbDeviceState.Device, devices[0].State);
        Assert.Equal("Pixel_7", devices[0].Model);
        Assert.Equal(1, devices[0].TransportId);

        Assert.Equal(AdbDeviceState.Unauthorized, devices[1].State);
        Assert.Null(devices[1].Model);

        Assert.Equal(AdbDeviceState.Offline, devices[2].State);
        Assert.Equal("192.168.1.5:5555", devices[2].Serial);
    }

    [Fact]
    public void ParsesNoPermissions()
    {
        const string output = """
            List of devices attached
            ????????????	no permissions (user in plugdev group; are your udev rules wrong?); see [http://developer.android.com/tools/device.html]
            """;

        var devices = AdbOutputParser.ParseDevices(output);

        var device = Assert.Single(devices);
        Assert.Equal(AdbDeviceState.NoPermissions, device.State);
    }

    [Fact]
    public void IgnoresDaemonNoise()
    {
        const string output = """
            * daemon not running; starting now at tcp:5037
            * daemon started successfully
            List of devices attached
            R58M12345	device
            """;

        var devices = AdbOutputParser.ParseDevices(output);

        var device = Assert.Single(devices);
        Assert.Equal("R58M12345", device.Serial);
        Assert.Equal(AdbDeviceState.Device, device.State);
    }
}
