namespace Joruvo.Core.Dependencies;

/// <summary>Stage of one dependency install, reported to the UI/CLI.</summary>
public enum DependencyPhase
{
    Preparing,
    Downloading,
    Verifying,
    Extracting,
    Installing,
    Completed,
    Failed,
}

/// <summary>Progress snapshot for one dependency.</summary>
public sealed record DependencyProgress(
    DependencyKind Kind,
    DependencyPhase Phase,
    string? Detail = null,
    long BytesReceived = 0,
    long? TotalBytes = null)
{
    /// <summary>0..1 when the total size is known; null when it is not.</summary>
    public double? Fraction => TotalBytes is > 0
        ? Math.Clamp((double)BytesReceived / TotalBytes.Value, 0d, 1d)
        : null;
}
