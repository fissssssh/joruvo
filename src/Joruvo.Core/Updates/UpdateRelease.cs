namespace Joruvo.Core.Updates;

public enum UpdateSeverity
{
    Normal,

    /// <summary>The release notes declare a security fix.</summary>
    Security,
}

/// <summary>One published release, normalised from the GitHub Releases API.</summary>
public sealed record UpdateRelease(
    JoruvoVersion Version,
    string Title,
    string Notes,
    Uri ReleasePage,
    DateTimeOffset? PublishedAt,
    UpdateSeverity Severity,
    JoruvoVersion? MinimumVersion,
    UpdateAsset? Installer = null)
{
    /// <summary>True when the release requires versions older than <see cref="MinimumVersion"/> to update.</summary>
    public bool IsMandatoryFor(JoruvoVersion currentVersion)
    {
        return MinimumVersion is { } minimum && currentVersion < minimum;
    }
}
