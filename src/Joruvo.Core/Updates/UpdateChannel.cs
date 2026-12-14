namespace Joruvo.Core.Updates;

/// <summary>Which release series an update check follows.</summary>
public enum UpdateChannel
{
    /// <summary>Published stable releases only.</summary>
    Stable,

    /// <summary>Stable releases plus the nightly prereleases built from main.</summary>
    Nightly,
}
