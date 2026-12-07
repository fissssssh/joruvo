namespace Joruvo.App;

/// <summary>
/// Update-check preferences and the last known release. Cached fields keep the notice visible across
/// restarts without another request; a cached mandatory version still triggers a fresh check so a
/// corrected release note cannot lock users out permanently.
/// </summary>
public sealed class UpdateSettings
{
    /// <summary>Check GitHub Releases at most once per day when the device manager opens.</summary>
    public bool AutoCheck { get; set; } = true;

    public DateTimeOffset? LastCheckUtc { get; set; }

    public string? LatestVersion { get; set; }

    public string? MinimumVersion { get; set; }

    public string? ReleaseUrl { get; set; }

    public bool Security { get; set; }
}
