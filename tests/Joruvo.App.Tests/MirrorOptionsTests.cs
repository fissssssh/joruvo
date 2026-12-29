namespace Joruvo.App.Tests;

public sealed class MirrorOptionsTests
{
    [Theory]
    [InlineData(-1, 1.0)]
    [InlineData(30, 0.7)]
    [InlineData(101, 0.0)]
    public void KeymapTransparency_NormalizesAndSurvivesClone(int percent, double opacity)
    {
        var settings = new MirrorSettings { KeymapTransparencyPercent = percent };
        settings.Normalize();
        Assert.Equal(opacity, settings.Clone().KeymapOpacity, 6);
    }

    [Fact]
    public void Normalize_ClampsInvalidValues()
    {
        var settings = new MirrorSettings
        {
            MaxSize = -5,
            MaxFps = 500,
            VideoBitRate = 1,
            VideoCodec = "vc1",
            AudioCodec = "mp3",
            AudioSource = "speaker",
            AudioBitRate = 999_999,
        };

        settings.Normalize();

        Assert.Equal(0, settings.MaxSize);
        Assert.Equal(240, settings.MaxFps);
        Assert.Equal(100_000, settings.VideoBitRate);
        Assert.Equal("h264", settings.VideoCodec);
        Assert.Equal("opus", settings.AudioCodec);
        Assert.Equal("output", settings.AudioSource);
        Assert.Equal(512_000, settings.AudioBitRate);
    }

    [Fact]
    public void Normalize_KeepsValidValues()
    {
        var settings = new MirrorSettings
        {
            MaxSize = 1280,
            MaxFps = 30,
            VideoBitRate = 4_000_000,
            VideoCodec = "h265",
            AudioCodec = "aac",
            AudioSource = "mic",
            AudioBitRate = 96_000,
        };

        settings.Normalize();

        Assert.Equal(1280, settings.MaxSize);
        Assert.Equal(30, settings.MaxFps);
        Assert.Equal(4_000_000, settings.VideoBitRate);
        Assert.Equal("h265", settings.VideoCodec);
        Assert.Equal("aac", settings.AudioCodec);
        Assert.Equal("mic", settings.AudioSource);
        Assert.Equal(96_000, settings.AudioBitRate);
    }

    [Fact]
    public void ZeroMaxFps_MeansUnlimited()
    {
        var settings = new MirrorSettings { MaxFps = 0 };

        settings.Normalize();

        Assert.Equal(0, settings.MaxFps);
        Assert.Contains("帧率不限", settings.Describe());

        var effective = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--max-fps", "0"]),
            new AppSettings { Mirror = settings });
        Assert.Equal(0, effective.MaxFps);
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var original = new MirrorSettings { MaxSize = 1920, Audio = true };
        var clone = original.Clone();

        clone.MaxSize = 720;
        clone.Audio = false;

        Assert.Equal(1920, original.MaxSize);
        Assert.True(original.Audio);
        Assert.Equal(720, clone.MaxSize);
        Assert.False(clone.Audio);
    }

    [Fact]
    public void TouchInjection_DefaultsToSdk()
    {
        Assert.Equal("sdk", new MirrorSettings().TouchInjection);
        Assert.Equal(MirrorSettings.DefaultTouchInjection, new MirrorSettings().TouchInjection);
    }

    [Fact]
    public void Normalize_KeepsKnownTouchInjection()
    {
        var settings = new MirrorSettings { TouchInjection = " UHID " };

        settings.Normalize();

        Assert.Equal("uhid", settings.TouchInjection);
    }

    [Fact]
    public void Normalize_FallsBackToSdkForUnknownTouchInjection()
    {
        var settings = new MirrorSettings { TouchInjection = "hid" };

        settings.Normalize();

        Assert.Equal(MirrorSettings.DefaultTouchInjection, settings.TouchInjection);
        Assert.Equal("sdk", settings.TouchInjection);
    }

    [Fact]
    public void Clone_CopiesTouchInjection()
    {
        var original = new MirrorSettings { TouchInjection = "uhid" };
        var clone = original.Clone();

        Assert.Equal("uhid", clone.TouchInjection);

        clone.TouchInjection = "sdk";
        Assert.Equal("uhid", original.TouchInjection);
        Assert.Equal("sdk", clone.TouchInjection);
    }

    [Fact]
    public void Resolve_UsesPersistedSettingsByDefault()
    {
        var settings = new AppSettings();
        settings.Mirror.VideoCodec = "h265";
        settings.Mirror.Audio = true;
        settings.Mirror.TunnelForward = true;

        var effective = EffectiveMirrorOptions.Resolve(AppOptions.Parse([]), settings);

        Assert.Equal(MirrorSettings.DefaultMaxSize, effective.MaxSize);
        Assert.Equal(MirrorSettings.DefaultMaxFps, effective.MaxFps);
        Assert.Equal(MirrorSettings.DefaultVideoBitRate, effective.VideoBitRate);
        Assert.Equal("h265", effective.VideoCodec);
        Assert.True(effective.Audio);
        Assert.True(effective.TunnelForward);
        Assert.False(effective.SoftwareDecode);
    }

    [Fact]
    public void Resolve_CommandLineWinsOverSettings()
    {
        var settings = new AppSettings();
        settings.Mirror.VideoCodec = "h265";
        settings.Mirror.Audio = false;
        settings.Mirror.TunnelForward = false;

        var options = AppOptions.Parse(
        [
            "--max-size", "1280",
            "--bitrate", "4000000",
            "--max-fps", "30",
            "--codec", "av1",
            "--audio",
            "--audio-codec", "aac",
            "--audio-source", "mic",
            "--audio-bitrate", "96000",
            "--forward",
            "--software",
        ]);

        var effective = EffectiveMirrorOptions.Resolve(options, settings);

        Assert.Equal(1280, effective.MaxSize);
        Assert.Equal(4_000_000, effective.VideoBitRate);
        Assert.Equal(30, effective.MaxFps);
        Assert.Equal("av1", effective.VideoCodec);
        Assert.True(effective.Audio);
        Assert.Equal("aac", effective.AudioCodec);
        Assert.Equal("mic", effective.AudioSource);
        Assert.Equal(96_000, effective.AudioBitRate);
        Assert.True(effective.TunnelForward);
        Assert.True(effective.SoftwareDecode);
    }

    [Fact]
    public void Resolve_NoAudioFlagWinsOverSettings()
    {
        var settings = new AppSettings();
        settings.Mirror.Audio = true;

        var effective = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--no-audio"]),
            settings);

        Assert.False(effective.Audio);
    }

    [Fact]
    public void CreateServerOptions_CopiesScrcpyConfiguration()
    {        var settings = new AppSettings();
        settings.Mirror.MaxSize = 1600;
        settings.Mirror.MaxFps = 90;
        settings.Mirror.VideoBitRate = 12_000_000;
        settings.Mirror.VideoCodec = "h265";
        settings.Mirror.Audio = true;
        settings.Mirror.AudioCodec = "aac";
        settings.Mirror.AudioSource = "mic";
        settings.Mirror.AudioBitRate = 96_000;
        settings.Mirror.StayAwake = false;
        settings.Mirror.PowerOn = false;
        settings.Mirror.ClipboardAutosync = false;
        settings.Mirror.ShowTouches = true;

        var effective = EffectiveMirrorOptions.Resolve(AppOptions.Parse([]), settings);
        var server = effective.CreateServerOptions("adb.exe", "server.jar");
        var arguments = server.BuildServerArguments();

        Assert.True(server.Video);
        Assert.True(server.Audio);
        Assert.True(server.Control);
        Assert.Equal("adb.exe", server.AdbPath);
        Assert.Equal("server.jar", server.ServerJarPath);
        Assert.Contains("max_size=1600", arguments);
        Assert.Contains("video_bit_rate=12000000", arguments);
        Assert.Contains("max_fps=90", arguments);
        Assert.Contains("video_codec=h265", arguments);
        Assert.Contains("audio_codec=aac", arguments);
        Assert.Contains("audio_source=mic", arguments);
        Assert.Contains("audio_bit_rate=96000", arguments);
        Assert.Contains("show_touches=true", arguments);
        Assert.Contains("power_on=false", arguments);
        Assert.Contains("clipboard_autosync=false", arguments);
        Assert.DoesNotContain("stay_awake=true", arguments);
    }

    [Fact]
    public void Normalize_FallsBackToSwapChainForUnknownRenderer()
    {
        var settings = new MirrorSettings { Renderer = "gdi" };

        settings.Normalize();

        Assert.Equal(MirrorSettings.DefaultRenderer, settings.Renderer);
        Assert.Equal("swapchain", settings.Renderer);
    }

    [Fact]
    public void Normalize_KeepsKnownRenderer()
    {
        var settings = new MirrorSettings { Renderer = "D3DImage" };

        settings.Normalize();

        Assert.Equal("d3dimage", settings.Renderer);
    }

    [Fact]
    public void Resolve_DefaultsToWindowedForDeviceSessions()
    {
        var effective = EffectiveMirrorOptions.Resolve(AppOptions.Parse(["--serial", "ABC"]), new AppSettings());

        Assert.Equal("swapchain", effective.Renderer);
        Assert.False(effective.StartFullscreen);
        Assert.True(effective.ShowHud);
        Assert.True(effective.VSync);
    }

    [Fact]
    public void Resolve_DeviceSessionHonorsStartFullscreen()
    {
        var settings = new AppSettings();
        settings.Mirror.StartFullscreen = true;

        var effective = EffectiveMirrorOptions.Resolve(AppOptions.Parse(["--serial", "ABC"]), settings);

        Assert.True(effective.StartFullscreen);
    }

    [Fact]
    public void Resolve_FilePlaybackDefaultsToWindowed()
    {
        var settings = new AppSettings();
        settings.Mirror.StartFullscreen = true;

        var effective = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--file", "recording.joruvo"]),
            settings);

        Assert.False(effective.StartFullscreen);
    }

    [Fact]
    public void Resolve_PresentationFlagsOverrideSettings()
    {
        var settings = new AppSettings();
        settings.Mirror.Renderer = "swapchain";
        settings.Mirror.StartFullscreen = true;
        settings.Mirror.ShowHud = true;
        settings.Mirror.VSync = true;

        var options = AppOptions.Parse(
        [
            "--renderer", "d3dimage",
            "--windowed",
            "--no-hud",
            "--no-vsync",
            "--file", "recording.joruvo",
        ]);

        var effective = EffectiveMirrorOptions.Resolve(options, settings);

        Assert.Equal("d3dimage", effective.Renderer);
        Assert.False(effective.StartFullscreen);
        Assert.False(effective.ShowHud);
        Assert.False(effective.VSync);
    }

    [Fact]
    public void Resolve_FullscreenFlagOverridesFilePlaybackDefault()
    {
        var effective = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--file", "recording.joruvo", "--fullscreen"]),
            new AppSettings());

        Assert.True(effective.StartFullscreen);
    }

    [Fact]
    public void Control_IsEnabledByDefault()
    {
        var effective = EffectiveMirrorOptions.Resolve(AppOptions.Parse(["--serial", "ABC"]), new AppSettings());

        Assert.True(effective.Control);
        var server = effective.CreateServerOptions("adb.exe", "server.jar");
        Assert.True(server.Control);
        Assert.DoesNotContain("control=false", server.BuildServerArguments());
    }

    [Fact]
    public void NoControlFlag_DisablesTheControlSocket()
    {
        var effective = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--no-control"]),
            new AppSettings());

        Assert.False(effective.Control);
        var server = effective.CreateServerOptions("adb.exe", "server.jar");
        Assert.False(server.Control);
        Assert.Contains("control=false", server.BuildServerArguments());
    }

    [Fact]
    public void Keymap_IsEnabledByDefault()
    {
        var effective = EffectiveMirrorOptions.Resolve(AppOptions.Parse(["--serial", "ABC"]), new AppSettings());

        Assert.True(effective.KeymapEnabled);
        Assert.False(effective.KeymapAutoSwitch);
        Assert.True(effective.ShowKeymapHud);
        Assert.True(effective.ShowKeymapOverlay);
        Assert.Null(effective.KeymapDirectory);
        Assert.Null(effective.KeymapProfile);
    }

    [Fact]
    public void Resolve_KeymapOptionsComeFromSettingsAndFlags()
    {
        var settings = new AppSettings();
        settings.Mirror.KeymapEnabled = true;
        settings.Mirror.KeymapAutoSwitch = true;
        settings.Mirror.KeymapDirectory = @"D:\keys";
        settings.Mirror.KeymapProfile = "和平精英（模板）";

        var effective = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--no-keymap", "--no-keymap-auto", "--keymap-dir", @"E:\profiles", "--keymap-profile", "combat"]),
            settings);

        Assert.False(effective.KeymapEnabled);
        Assert.False(effective.KeymapAutoSwitch);
        Assert.Equal(@"E:\profiles", effective.KeymapDirectory);
        Assert.Equal("combat", effective.KeymapProfile);
    }

    [Fact]
    public void Normalize_TrimsKeymapDirectory()
    {
        var settings = new MirrorSettings
        {
            KeymapDirectory = "  C:\\keys  ",
            KeymapProfile = "  ",
        };

        settings.Normalize();

        Assert.Equal("C:\\keys", settings.KeymapDirectory);
        Assert.Null(settings.KeymapProfile);
    }

    [Fact]
    public void PlanFor_KeymapChanges_AreLive()
    {
        var current = EffectiveMirrorOptions.Resolve(AppOptions.Parse(["--serial", "ABC"]), new AppSettings());

        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, current with { KeymapEnabled = false }));
        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, current with { KeymapAutoSwitch = true }));
        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, current with { KeymapDirectory = "C:\\keys" }));
        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, current with { KeymapProfile = "pubg.json" }));
        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, current with { ShowKeymapHud = false }));
        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, current with { ShowKeymapOverlay = false }));
    }

    [Fact]
    public void OverlayFlag_OverridesSettings()
    {
        var settings = new AppSettings();
        settings.Mirror.ShowKeymapOverlay = false;

        var effective = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--serial", "ABC", "--keymap-overlay"]),
            settings);
        Assert.True(effective.ShowKeymapOverlay);

        var disabled = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--serial", "ABC", "--no-keymap-overlay"]),
            new AppSettings { Mirror = new MirrorSettings { ShowKeymapOverlay = true } });
        Assert.False(disabled.ShowKeymapOverlay);
    }

    [Fact]
    public void PlanFor_ControlToggle_RequiresReconnect()
    {
        var current = EffectiveMirrorOptions.Resolve(AppOptions.Parse(["--serial", "ABC"]), new AppSettings());

        Assert.Equal(SettingsApplyPlan.Reconnect, EffectiveMirrorOptions.PlanFor(current, current with { Control = false }));
    }

    [Fact]
    public void Parse_TouchInjection_IsCaseInsensitive()
    {
        Assert.Null(AppOptions.Parse([]).TouchInjection);
        Assert.Equal("sdk", AppOptions.Parse(["--inject", "SDK"]).TouchInjection);
        Assert.Equal("uhid", AppOptions.Parse(["--inject", " UHID "]).TouchInjection);
    }

    [Fact]
    public void Parse_UnknownTouchInjection_IsTreatedAsUnspecified()
    {
        Assert.Null(AppOptions.Parse(["--inject", "hid"]).TouchInjection);
        Assert.Null(AppOptions.Parse(["--inject"]).TouchInjection);
    }

    [Fact]
    public void Resolve_TouchInjectionComesFromSettingsAndFlag()
    {
        var settings = new AppSettings();
        settings.Mirror.TouchInjection = "uhid";

        var fromSettings = EffectiveMirrorOptions.Resolve(AppOptions.Parse([]), settings);
        Assert.Equal("uhid", fromSettings.TouchInjection);

        var overridden = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--inject", "SDK"]),
            settings);
        Assert.Equal("sdk", overridden.TouchInjection);
    }

    [Fact]
    public void Resolve_InvalidTouchInjectionFlag_KeepsSettingsValue()
    {
        var settings = new AppSettings();
        settings.Mirror.TouchInjection = "uhid";

        var effective = EffectiveMirrorOptions.Resolve(
            AppOptions.Parse(["--inject", "not-a-mode"]),
            settings);

        Assert.Equal("uhid", effective.TouchInjection);
    }

    [Fact]
    public void Parse_NoDependencyDownload_IsOptIn()
    {
        Assert.False(AppOptions.Parse([]).NoDependencyDownload);
        Assert.True(AppOptions.Parse(["--no-dep-download"]).NoDependencyDownload);
    }
}
