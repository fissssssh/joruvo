using Joruvo.Core.Session;

namespace Joruvo.Core.Tests;

public sealed class ScrcpyServerOptionsTests
{
    [Fact]
    public void Defaults_ForwardVideoAndKeepDefaultAudioCodec()
    {
        var arguments = new ScrcpyServerOptions().BuildServerArguments();

        Assert.Contains("max_size=1920", arguments);
        Assert.Contains("video_bit_rate=8000000", arguments);
        Assert.Contains("max_fps=60", arguments);
        Assert.Contains("stay_awake=true", arguments);
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("video_codec=", StringComparison.Ordinal));
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("audio_", StringComparison.Ordinal));
        Assert.DoesNotContain("audio=false", arguments);
        Assert.DoesNotContain("video=false", arguments);
        Assert.DoesNotContain("control=false", arguments);
        Assert.DoesNotContain("tunnel_forward=true", arguments);
    }

    [Fact]
    public void AudioOptions_AreForwarded()
    {
        var arguments = new ScrcpyServerOptions
        {
            Audio = true,
            AudioCodec = "aac",
            AudioSource = "mic",
            AudioBitRate = 96_000,
        }.BuildServerArguments();

        Assert.Contains("audio_codec=aac", arguments);
        Assert.Contains("audio_source=mic", arguments);
        Assert.Contains("audio_bit_rate=96000", arguments);
    }

    [Fact]
    public void DisabledStreams_AreForwarded()
    {
        var arguments = new ScrcpyServerOptions
        {
            Video = false,
            Audio = false,
            Control = false,
        }.BuildServerArguments();

        Assert.Contains("video=false", arguments);
        Assert.Contains("audio=false", arguments);
        Assert.Contains("control=false", arguments);
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("max_size=", StringComparison.Ordinal));
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("video_bit_rate=", StringComparison.Ordinal));
    }

    [Fact]
    public void ConnectionAndDeviceOptions_AreForwarded()
    {
        var arguments = new ScrcpyServerOptions
        {
            TunnelForward = true,
            PowerOn = false,
            ClipboardAutosync = false,
            ShowTouches = true,
        }.BuildServerArguments();

        Assert.Contains("tunnel_forward=true", arguments);
        Assert.Contains("power_on=false", arguments);
        Assert.Contains("clipboard_autosync=false", arguments);
        Assert.Contains("show_touches=true", arguments);
    }

    [Fact]
    public void ZeroMaxFps_MeansUnlimitedAndIsOmitted()
    {
        var arguments = new ScrcpyServerOptions { MaxFps = 0 }.BuildServerArguments();

        Assert.DoesNotContain(arguments, argument => argument.StartsWith("max_fps=", StringComparison.Ordinal));
    }

    [Fact]
    public void VideoCodec_IsOnlySentWhenNotH264()
    {
        Assert.DoesNotContain(
            "video_codec=h264",
            new ScrcpyServerOptions { VideoCodec = "h264" }.BuildServerArguments());
        Assert.Contains(
            "video_codec=h265",
            new ScrcpyServerOptions { VideoCodec = "h265" }.BuildServerArguments());
    }

    [Fact]
    public void TunnelOverride_AppliesToTheCommandLine()
    {
        var options = new ScrcpyServerOptions { TunnelForward = false };

        Assert.Contains("tunnel_forward=true", options.BuildServerArguments(tunnelForward: true));
        Assert.DoesNotContain("tunnel_forward=true", options.BuildServerArguments(tunnelForward: false));
    }
}
