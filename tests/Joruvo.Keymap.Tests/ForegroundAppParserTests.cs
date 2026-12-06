namespace Joruvo.Keymap.Tests;

public sealed class ForegroundAppParserTests
{
    [Fact]
    public void ParsesCurrentFocus()
    {
        const string output = """
        WINDOW MANAGER WINDOWS (dumpsys window windows)
          Window #0 Window{7f1a2b3 u0 com.tencent.tmgp.pubgmhd/com.tencent.tmgp.pubgmhd.SGameActivity}:
            mCurrentFocus=Window{7f1a2b3 u0 com.tencent.tmgp.pubgmhd/com.tencent.tmgp.pubgmhd.SGameActivity}
            mFocusedApp=ActivityRecord{9c0 u0 com.tencent.tmgp.pubgmhd/.SGameActivity t42}
        """;

        Assert.Equal("com.tencent.tmgp.pubgmhd", ForegroundAppParser.ParsePackage(output));
    }

    [Fact]
    public void FallsBackToFocusedAppWhenFocusIsNull()
    {
        const string output = """
          mCurrentFocus=null
          mFocusedApp=ActivityRecord{9c0 u0 com.android.settings/.Settings t11}
        """;

        Assert.Equal("com.android.settings", ForegroundAppParser.ParsePackage(output));
    }

    [Fact]
    public void FallsBackToResumedActivity()
    {
        const string output = """
          mResumedActivity: ActivityRecord{d21 u0 com.miHoYo.Yuanshen/com.miHoYo.GetMobileInfo.MainActivity t8}
        """;

        Assert.Equal("com.miHoYo.Yuanshen", ForegroundAppParser.ParsePackage(output));
    }

    [Fact]
    public void ReturnsNullForLockScreenOrGarbage()
    {
        Assert.Null(ForegroundAppParser.ParsePackage(null));
        Assert.Null(ForegroundAppParser.ParsePackage(string.Empty));
        Assert.Null(ForegroundAppParser.ParsePackage("mCurrentFocus=Window{abc u0 NotificationShade}"));
        Assert.Null(ForegroundAppParser.ParsePackage("not a window dump"));
    }

    [Fact]
    public void IgnoresMalformedPackageWithoutDot()
    {
        const string output = """
          mCurrentFocus=Window{abc u0 systemui/SystemUi}
          mFocusedApp=ActivityRecord{def u0 com.valid.app/.Main t1}
        """;

        Assert.Equal("com.valid.app", ForegroundAppParser.ParsePackage(output));
    }
}
