namespace Joruvo.Core.Dependencies;

/// <summary>Where a runtime dependency install may download from.</summary>
public enum DependencySourceMode
{
    /// <summary>Domestic mirrors first, official Google/GitHub endpoints as fallback (the default).</summary>
    Auto,

    /// <summary>Official Google/GitHub endpoints only.</summary>
    Official,
}

/// <summary>
/// Parsing and environment handling for <see cref="DependencySourceMode"/>. The environment variable
/// is the escape hatch for scripts and CI; the regular UI/CLI setting is the normal path.
/// </summary>
public static class DependencySourceModes
{
    public const string EnvironmentVariable = "JORUVO_DEP_SOURCE";

    /// <summary>Accepts <c>auto</c>/<c>cn</c>/<c>domestic</c> and <c>official</c>/<c>google</c>/<c>github</c>.</summary>
    public static bool TryParse(string? value, out DependencySourceMode mode)
    {
        mode = DependencySourceMode.Auto;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case "auto":
            case "cn":
            case "china":
            case "domestic":
                mode = DependencySourceMode.Auto;
                return true;
            case "official":
            case "google":
            case "github":
                mode = DependencySourceMode.Official;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Reads the environment override; an unset or invalid value means <see cref="DependencySourceMode.Auto"/>.</summary>
    public static DependencySourceMode FromEnvironment()
    {
        return TryParse(Environment.GetEnvironmentVariable(EnvironmentVariable), out var mode)
            ? mode
            : DependencySourceMode.Auto;
    }

    /// <summary>Applies the environment override on top of the configured value (invalid values are ignored).</summary>
    public static DependencySourceMode Resolve(DependencySourceMode configured)
    {
        return TryParse(Environment.GetEnvironmentVariable(EnvironmentVariable), out var mode)
            ? mode
            : configured;
    }

    public static string Describe(DependencySourceMode mode) => mode switch
    {
        DependencySourceMode.Official => "官方源",
        _ => "自动（国内优先，失败回退官方）",
    };
}
