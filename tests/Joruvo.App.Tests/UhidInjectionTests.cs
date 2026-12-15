namespace Joruvo.App.Tests;

public sealed class MirrorSessionProbeTests
{
    [Fact]
    public void Parse_ReportsAvailableUhidWithRotation()
    {
        var result = MirrorSessionProbe.Parse("sdk=30\nuhid=ok\nSurfaceOrientation: 1\n");

        Assert.True(result.IsUhidAvailable);
        Assert.Equal(30, result.ApiLevel);
        Assert.True(result.RotationKnown);
        Assert.Equal(90, result.RotationDegrees);
    }

    [Theory]
    [InlineData(26)]
    [InlineData(25)]
    [InlineData(21)]
    public void Parse_RejectsAndroidBelow81(int apiLevel)
    {
        var result = MirrorSessionProbe.Parse($"sdk={apiLevel}\nuhid=ok\nSurfaceOrientation: 0\n");

        Assert.False(result.IsUhidAvailable);
        Assert.Equal(UhidAvailability.UnsupportedAndroid, result.UhidStatus);
        Assert.Contains("Android 8.1+", result.DescribeUhidStatus());
    }

    [Fact]
    public void Parse_AcceptsApi27Boundary()
    {
        var result = MirrorSessionProbe.Parse("sdk=27\nuhid=ok\nSurfaceOrientation: 0\n");

        Assert.True(result.IsUhidAvailable);
        Assert.Equal(27, result.ApiLevel);
    }

    [Fact]
    public void Parse_ReportsMissingDeviceNode()
    {
        var result = MirrorSessionProbe.Parse("sdk=30\nuhid=missing\n");

        Assert.False(result.IsUhidAvailable);
        Assert.Equal(UhidAvailability.DeviceMissing, result.UhidStatus);
        Assert.Contains("/dev/uhid", result.DescribeUhidStatus());
    }

    [Fact]
    public void Parse_ReportsDeniedDeviceNode()
    {
        var result = MirrorSessionProbe.Parse("sdk=30\nuhid=denied\n");

        Assert.False(result.IsUhidAvailable);
        Assert.Equal(UhidAvailability.DeviceAccessDenied, result.UhidStatus);
        Assert.Contains("权限", result.DescribeUhidStatus());
    }

    [Fact]
    public void Parse_UnknownOutputFallsBack()
    {
        var result = MirrorSessionProbe.Parse("unexpected output");

        Assert.False(result.IsUhidAvailable);
        Assert.Equal(UhidAvailability.Unknown, result.UhidStatus);
        Assert.False(result.RotationKnown);
    }

    [Fact]
    public void Parse_AvailableWithoutApiLevelFallsBack()
    {
        var result = MirrorSessionProbe.Parse("uhid=ok\n");

        Assert.False(result.IsUhidAvailable);
        Assert.Equal(UhidAvailability.Unknown, result.UhidStatus);
    }

    [Fact]
    public void Parse_ReadsCurrentOrientationFromDisplayDump()
    {
        var result = MirrorSessionProbe.Parse("sdk=30\nuhid=ok\nmCurrentOrientation=2\n");

        Assert.True(result.RotationKnown);
        Assert.Equal(180, result.RotationDegrees);
    }

    [Fact]
    public void ProbeFailed_IsUnavailableAndExplainsWhy()
    {
        var result = MirrorSessionProbeResult.ProbeFailed("adb timeout");

        Assert.False(result.IsUhidAvailable);
        Assert.Equal(UhidAvailability.Unknown, result.UhidStatus);
        Assert.Contains("adb timeout", result.DescribeUhidStatus());
    }

    [Fact]
    public void Command_ChecksApiDeviceNodeAndRotation()
    {
        Assert.Contains("getprop ro.build.version.sdk", MirrorSessionProbe.Command);
        Assert.Contains("/dev/uhid", MirrorSessionProbe.Command);
        Assert.Contains("SurfaceOrientation", MirrorSessionProbe.Command);
    }
}

public sealed class DisplayRotationProbeTests
{
    [Theory]
    [InlineData("SurfaceOrientation: 0", 0)]
    [InlineData("SurfaceOrientation: 1", 90)]
    [InlineData("SurfaceOrientation: 2", 180)]
    [InlineData("SurfaceOrientation: 3", 270)]
    [InlineData("mCurrentOrientation=0", 0)]
    [InlineData("mCurrentOrientation=2", 180)]
    [InlineData("mCurrentOrientation=3", 270)]
    public void TryParse_MapsSurfaceRotationToDegrees(string output, int expected)
    {
        Assert.True(DisplayRotationProbe.TryParse(output, out var degrees));
        Assert.Equal(expected, degrees);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no rotation here")]
    [InlineData("SurfaceOrientation: 4")]
    [InlineData("mCurrentOrientation=9")]
    public void TryParse_RejectsUnknownOutput(string output)
    {
        Assert.False(DisplayRotationProbe.TryParse(output, out var degrees));
        Assert.Equal(0, degrees);
    }

    [Fact]
    public void TryParse_AcceptsNullOutput()
    {
        Assert.False(DisplayRotationProbe.TryParse(null, out var degrees));
        Assert.Equal(0, degrees);
    }
}

public sealed class TouchInjectionPolicyTests
{
    private static readonly MirrorSessionProbeResult Available =
        new(UhidAvailability.Available, 30, 0, true, string.Empty);

    [Fact]
    public void Choose_SdkNeverNeedsUhid()
    {
        Assert.False(TouchInjectionPolicy.IsUhidRequested("sdk"));
        var choice = TouchInjectionPolicy.Choose("sdk", Available);

        Assert.Equal(TouchInjectionSink.Sdk, choice.Sink);
        Assert.Contains("SDK 注入", choice.LogMessage);
    }

    [Fact]
    public void Choose_NullOrUnknownSettingFallsBackToSdk()
    {
        Assert.Equal(TouchInjectionSink.Sdk, TouchInjectionPolicy.Choose(null, Available).Sink);
        Assert.Equal(TouchInjectionSink.Sdk, TouchInjectionPolicy.Choose("nonsense", Available).Sink);
    }

    [Fact]
    public void Choose_UhidUsesVirtualDeviceWhenAvailable()
    {
        Assert.True(TouchInjectionPolicy.IsUhidRequested("UHID"));
        var choice = TouchInjectionPolicy.Choose("uhid", Available);

        Assert.Equal(TouchInjectionSink.Uhid, choice.Sink);
        Assert.Contains("虚拟触摸屏（UHID）", choice.LogMessage);
    }

    [Fact]
    public void Choose_UhidFallsBackForOldAndroid()
    {
        AssertFallback(
            new MirrorSessionProbeResult(UhidAvailability.UnsupportedAndroid, 26, 0, false, string.Empty),
            "Android 8.1+");
    }

    [Fact]
    public void Choose_UhidFallsBackForMissingDevice()
    {
        AssertFallback(
            new MirrorSessionProbeResult(UhidAvailability.DeviceMissing, 30, 0, false, string.Empty),
            "/dev/uhid");
    }

    [Fact]
    public void Choose_UhidFallsBackForDeniedDevice()
    {
        AssertFallback(
            new MirrorSessionProbeResult(UhidAvailability.DeviceAccessDenied, 30, 0, false, string.Empty),
            "权限");
    }

    [Fact]
    public void Choose_UhidFallsBackWhenProbeIsUnknown()
    {
        AssertFallback(
            new MirrorSessionProbeResult(UhidAvailability.Unknown, 30, 0, false, string.Empty),
            "无法确认");
    }

    private static void AssertFallback(MirrorSessionProbeResult probe, string reason)
    {
        var choice = TouchInjectionPolicy.Choose("uhid", probe);

        Assert.Equal(TouchInjectionSink.Sdk, choice.Sink);
        Assert.StartsWith(TouchInjectionPolicy.FallbackMessage, choice.LogMessage);
        Assert.Contains(reason, choice.LogMessage);
        Assert.Contains("设置 → 控制与输入", choice.LogMessage);
    }

    [Fact]
    public void FallbackLog_ContainsRequiredMessageAndNextStep()
    {
        var message = TouchInjectionPolicy.FallbackLog("确认失败");

        Assert.StartsWith("输入：虚拟触摸屏不可用，已回退到 SDK 注入", message);
        Assert.Contains("确认失败", message);
        Assert.Contains("SDK 注入", message);
    }
}

public sealed class UhidDeviceProbeTests
{
    [Fact]
    public void ContainsDevice_FindsTheUhidDeviceName()
    {
        Assert.True(UhidDeviceProbe.ContainsDevice("  Device 5: Joruvo Touch\n"));
        Assert.True(UhidDeviceProbe.ContainsDevice("joruvo touch"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  Device 4: gpio-keys\n")]
    public void ContainsDevice_RejectsOtherOutput(string output)
    {
        Assert.False(UhidDeviceProbe.ContainsDevice(output));
    }

    [Fact]
    public void Command_LooksForTheUhidDeviceInDumpsysInput()
    {
        Assert.Contains("dumpsys input", UhidDeviceProbe.Command);
        Assert.Contains("Joruvo Touch", UhidDeviceProbe.Command);
    }
}
