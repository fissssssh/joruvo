using System.Reflection;
using Joruvo.Core.Updates;

namespace Joruvo.App;

/// <summary>The running application version, normalised for update comparison and display.</summary>
public static class AppVersion
{
    public static JoruvoVersion Current { get; } = Resolve();

    public static string Display => Current.ToString();

    private static JoruvoVersion Resolve()
    {
        var assembly = typeof(AppVersion).Assembly;
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        if (JoruvoVersion.TryParse(informational, out var version))
        {
            return version;
        }

        return JoruvoVersion.TryParse(assembly.GetName().Version?.ToString(), out var fallback)
            ? fallback
            : new JoruvoVersion(0, 0, 0);
    }
}
