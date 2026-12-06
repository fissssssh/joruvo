namespace Joruvo.Core.Dependencies;

/// <summary>How a dependency was found on this machine (used by the UI/CLI status output).</summary>
public enum DependencySource
{
    /// <summary>No usable copy was found.</summary>
    Missing,

    /// <summary>Found in the managed, per-user dependency folder.</summary>
    Managed,

    /// <summary>Found through a bundled folder, an environment variable, the Android SDK or PATH.</summary>
    External,
}

/// <summary>Result of probing one dependency.</summary>
public sealed record DependencyStatus(
    DependencyKind Kind,
    bool Present,
    string? Path,
    DependencySource Source)
{
    public string Id => DependencyKinds.Id(Kind);
}
