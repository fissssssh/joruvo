using Joruvo.Core.Updates;

namespace Joruvo.App.Tests;

public sealed class UpdateSettingsTests
{
    [Fact]
    public void DefaultsToStableChannelAndAutoCheck()
    {
        var settings = new UpdateSettings();

        Assert.Equal(UpdateChannel.Stable, settings.Channel);
        Assert.True(settings.AutoCheck);
    }

    [Fact]
    public void Normalize_ResetsUnknownChannelValues()
    {
        var settings = new UpdateSettings
        {
            Channel = (UpdateChannel)42,
            LastCheckChannel = (UpdateChannel)7,
        };

        settings.Normalize();

        Assert.Equal(UpdateSettings.DefaultChannel, settings.Channel);
        Assert.Null(settings.LastCheckChannel);
    }

    [Fact]
    public void Normalize_KeepsValidChannels()
    {
        var settings = new UpdateSettings
        {
            Channel = UpdateChannel.Nightly,
            LastCheckChannel = UpdateChannel.Nightly,
        };

        settings.Normalize();

        Assert.Equal(UpdateChannel.Nightly, settings.Channel);
        Assert.Equal(UpdateChannel.Nightly, settings.LastCheckChannel);
    }

    [Theory]
    [InlineData(UpdateChannel.Stable, UpdateChannel.Stable, true)]
    [InlineData(UpdateChannel.Stable, UpdateChannel.Nightly, false)]
    [InlineData(UpdateChannel.Nightly, UpdateChannel.Nightly, true)]
    [InlineData(UpdateChannel.Nightly, UpdateChannel.Stable, false)]
    public void HasCachedResultFor_RequiresMatchingChannel(
        UpdateChannel cachedChannel,
        UpdateChannel requestedChannel,
        bool expected)
    {
        var settings = new UpdateSettings
        {
            LatestVersion = "0.7.3",
            LastCheckChannel = cachedChannel,
        };

        Assert.Equal(expected, settings.HasCachedResultFor(requestedChannel));
    }

    [Fact]
    public void HasCachedResultFor_TreatsLegacySettingsAsStable()
    {
        var settings = new UpdateSettings { LatestVersion = "0.7.3", LastCheckChannel = null };

        Assert.True(settings.HasCachedResultFor(UpdateChannel.Stable));
        Assert.False(settings.HasCachedResultFor(UpdateChannel.Nightly));
    }

    [Fact]
    public void HasCachedResultFor_NeedsACachedVersion()
    {
        var settings = new UpdateSettings
        {
            LatestVersion = null,
            LastCheckChannel = UpdateChannel.Nightly,
        };

        Assert.False(settings.HasCachedResultFor(UpdateChannel.Nightly));
    }
}
