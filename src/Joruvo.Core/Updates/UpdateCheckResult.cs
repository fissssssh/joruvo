namespace Joruvo.Core.Updates;

public enum UpdateCheckStatus
{
    UpToDate,

    /// <summary>A newer release is available but the current version may keep running.</summary>
    UpdateAvailable,

    /// <summary>The current version is below the release's minimum supported version.</summary>
    Mandatory,

    Failed,
}

/// <summary>Outcome of one update check. Expected network and format errors are returned, not thrown.</summary>
public sealed record UpdateCheckResult
{
    private UpdateCheckResult(
        UpdateCheckStatus status,
        JoruvoVersion currentVersion,
        UpdateRelease? release,
        string? error)
    {
        Status = status;
        CurrentVersion = currentVersion;
        Release = release;
        Error = error;
    }

    public UpdateCheckStatus Status { get; }

    public JoruvoVersion CurrentVersion { get; }

    public UpdateRelease? Release { get; }

    public string? Error { get; }

    public bool HasUpdate => Status is UpdateCheckStatus.UpdateAvailable or UpdateCheckStatus.Mandatory;

    public static UpdateCheckResult UpToDate(JoruvoVersion currentVersion)
    {
        return new UpdateCheckResult(UpdateCheckStatus.UpToDate, currentVersion, null, null);
    }

    public static UpdateCheckResult Available(JoruvoVersion currentVersion, UpdateRelease release)
    {
        ArgumentNullException.ThrowIfNull(release);
        var status = release.IsMandatoryFor(currentVersion)
            ? UpdateCheckStatus.Mandatory
            : UpdateCheckStatus.UpdateAvailable;
        return new UpdateCheckResult(status, currentVersion, release, null);
    }

    public static UpdateCheckResult Failed(JoruvoVersion currentVersion, string error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        return new UpdateCheckResult(UpdateCheckStatus.Failed, currentVersion, null, error);
    }
}
