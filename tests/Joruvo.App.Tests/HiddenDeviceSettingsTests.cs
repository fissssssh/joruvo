namespace Joruvo.App.Tests;

public sealed class HiddenDeviceSettingsTests
{
    [Fact]
    public void HideUnhideAndRestore_ManageSerialsCleanly()
    {
        var settings = new AppSettings();
        const string mdnsSerial = "adb-453b2ffe-lQt644._adb-tls-connect._tcp";

        Assert.False(settings.IsDeviceHidden(mdnsSerial));
        Assert.True(settings.HideDevice($"  {mdnsSerial}  "));
        Assert.False(settings.HideDevice(mdnsSerial));
        Assert.True(settings.IsDeviceHidden(mdnsSerial));

        Assert.True(settings.HideDevice("192.168.1.5:5555"));
        Assert.Equal(2, settings.HiddenDeviceSerials.Count);

        Assert.True(settings.UnhideDevice("192.168.1.5:5555"));
        Assert.False(settings.IsDeviceHidden("192.168.1.5:5555"));
        Assert.True(settings.IsDeviceHidden(mdnsSerial));

        Assert.Equal(1, settings.RestoreHiddenDevices());
        Assert.Equal(0, settings.RestoreHiddenDevices());
        Assert.Empty(settings.HiddenDeviceSerials);
    }

    [Fact]
    public void NormalizeHiddenDevices_TrimsDeduplicatesAndDropsEmpty()
    {
        var settings = new AppSettings
        {
            HiddenDeviceSerials =
            [
                " ",
                "",
                " 192.168.1.5:5555 ",
                "192.168.1.5:5555",
                "adb-453b2ffe-lQt644._adb-tls-connect._tcp",
            ],
        };

        settings.NormalizeHiddenDevices();

        Assert.Equal(
            ["192.168.1.5:5555", "adb-453b2ffe-lQt644._adb-tls-connect._tcp"],
            settings.HiddenDeviceSerials);
    }
}
