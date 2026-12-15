namespace Joruvo.App.Tests;

public sealed class SettingsApplyPlanTests
{
    [Fact]
    public void Normalize_ClampsLocalAudioSettings()
    {
        var settings = new MirrorSettings { AudioBufferMs = 5, VolumePercent = 250 };

        settings.Normalize();

        Assert.Equal(40, settings.AudioBufferMs);
        Assert.Equal(100, settings.VolumePercent);
    }

    [Fact]
    public void Resolve_CarriesLocalAudioSettings()
    {
        var settings = new AppSettings();
        settings.Mirror.Audio = true;
        settings.Mirror.AudioBufferMs = 150;
        settings.Mirror.VolumePercent = 40;
        settings.Mirror.Muted = true;

        var effective = EffectiveMirrorOptions.Resolve(AppOptions.Parse([]), settings);

        Assert.Equal(150, effective.AudioBufferMs);
        Assert.Equal(40, effective.VolumePercent);
        Assert.True(effective.Muted);
    }

    [Fact]
    public void PlanFor_UnchangedOptions_IsNone()
    {
        var current = Resolve(_ => { });
        var updated = Resolve(_ => { });

        Assert.Equal(SettingsApplyPlan.None, EffectiveMirrorOptions.PlanFor(current, updated));
    }

    [Fact]
    public void PlanFor_LocalAudioChanges_AreLive()
    {
        var current = Resolve(_ => { });
        var volume = Resolve(settings => settings.VolumePercent = 30);
        var buffer = Resolve(settings => settings.AudioBufferMs = 200);
        var mute = Resolve(settings => settings.Muted = true);

        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, volume));
        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, buffer));
        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, mute));
    }

    [Fact]
    public void PlanFor_HudChange_IsLive()
    {
        var current = Resolve(_ => { });
        var updated = Resolve(settings => settings.ShowHud = false);

        Assert.Equal(SettingsApplyPlan.Live, EffectiveMirrorOptions.PlanFor(current, updated));
    }

    [Fact]
    public void PlanFor_StreamOptions_RequireReconnect()
    {
        var current = Resolve(_ => { });
        var bitrate = Resolve(settings => settings.VideoBitRate = 4_000_000);
        var audio = Resolve(settings => settings.Audio = false);
        var decode = Resolve(settings => settings.SoftwareDecode = true);

        Assert.Equal(SettingsApplyPlan.Reconnect, EffectiveMirrorOptions.PlanFor(current, bitrate));
        Assert.Equal(SettingsApplyPlan.Reconnect, EffectiveMirrorOptions.PlanFor(current, audio));
        Assert.Equal(SettingsApplyPlan.Reconnect, EffectiveMirrorOptions.PlanFor(current, decode));
    }

    [Fact]
    public void PlanFor_RendererOrVsync_NeedsNewWindow()
    {
        var current = Resolve(_ => { });
        var renderer = Resolve(settings => settings.Renderer = "d3dimage");
        var vsync = Resolve(settings => settings.VSync = false);

        Assert.Equal(SettingsApplyPlan.NewWindow, EffectiveMirrorOptions.PlanFor(current, renderer));
        Assert.Equal(SettingsApplyPlan.NewWindow, EffectiveMirrorOptions.PlanFor(current, vsync));
    }

    [Fact]
    public void PlanFor_StartupOnlyFlag_IsNone()
    {
        var current = Resolve(settings => settings.StartFullscreen = true);
        var updated = Resolve(settings => settings.StartFullscreen = false);

        Assert.Equal(SettingsApplyPlan.None, EffectiveMirrorOptions.PlanFor(current, updated));
    }

    [Fact]
    public void PlanFor_TouchInjectionChange_IsStartupOnly()
    {
        var current = Resolve(_ => { });
        var updated = Resolve(settings => settings.TouchInjection = "uhid");

        Assert.Equal(SettingsApplyPlan.None, EffectiveMirrorOptions.PlanFor(current, updated));
        Assert.Equal(SettingsApplyPlan.None, EffectiveMirrorOptions.PlanFor(updated, current));
    }

    private static EffectiveMirrorOptions Resolve(Action<MirrorSettings> configure)
    {
        var settings = new AppSettings();
        configure(settings.Mirror);
        return EffectiveMirrorOptions.Resolve(AppOptions.Parse([]), settings);
    }
}
