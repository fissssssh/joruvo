using Joruvo.Core.Dependencies;

namespace Joruvo.App;

/// <summary>
/// Download-source preference for the runtime dependencies. Persisted in <c>settings.json</c>; the
/// <c>JORUVO_DEP_SOURCE</c> environment variable overrides it for one process.
/// </summary>
public sealed class DependencySettings
{
    /// <summary>Domestic mirrors first by default, so a first run works without a proxy.</summary>
    public DependencySourceMode Source { get; set; } = DependencySourceMode.Auto;

    public void Normalize()
    {
        if (!Enum.IsDefined(Source))
        {
            Source = DependencySourceMode.Auto;
        }
    }
}
