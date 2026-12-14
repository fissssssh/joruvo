using Joruvo.Core.Updates;

namespace Joruvo.App;

/// <summary>
/// Update-check preferences and the last known release. Cached fields keep the notice visible across
/// restarts without another request; a cached mandatory version still triggers a fresh check so a
/// corrected release note cannot lock users out permanently.
/// </summary>
public sealed class UpdateSettings
{
    public const UpdateChannel DefaultChannel = UpdateChannel.Stable;

    /// <summary>Release series followed by update checks; the nightly channel also sees prereleases.</summary>
    public UpdateChannel Channel { get; set; } = DefaultChannel;

    /// <summary>Channel of the last successful check, so switching channels checks again immediately.</summary>
    public UpdateChannel? LastCheckChannel { get; set; }

    /// <summary>Check GitHub Releases at most once per day when the device manager opens.</summary>
    public bool AutoCheck { get; set; } = true;

    public DateTimeOffset? LastCheckUtc { get; set; }

    public string? LatestVersion { get; set; }

    public string? MinimumVersion { get; set; }

    public string? ReleaseUrl { get; set; }

    public bool Security { get; set; }

    /// <summary>Direct-download installer metadata from the last successful check.</summary>
    public string? InstallerUrl { get; set; }

    public string? InstallerSha256 { get; set; }

    public long InstallerSize { get; set; }

    public void Normalize()
    {
        if (!Enum.IsDefined(Channel))
        {
            Channel = DefaultChannel;
        }

        if (LastCheckChannel is { } channel && !Enum.IsDefined(channel))
        {
            LastCheckChannel = null;
        }
    }

    /// <summary>
    /// True when the cached release belongs to the given channel. Settings written before the
    /// channel existed only cached stable releases, so a missing channel counts as stable.
    /// </summary>
    public bool HasCachedResultFor(UpdateChannel channel)
    {
        return LatestVersion is not null && (LastCheckChannel ?? DefaultChannel) == channel;
    }
}
