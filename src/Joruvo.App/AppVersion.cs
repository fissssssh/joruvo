using System.Reflection;
using Joruvo.Core.Updates;

namespace Joruvo.App;

/// <summary>The running application version, normalised for update comparison and display.</summary>
public static class AppVersion
{
    public static JoruvoVersion Current { get; } = Resolve();

    /// <summary>Version text shown in the UI. Nightly builds keep their pre-release suffix.</summary>
    public static string Display { get; } = FormatDisplay(InformationalVersionText, Current);

    private static string? InformationalVersionText =>
        typeof(AppVersion).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

    /// <summary>
    /// Drops the build metadata ("+&lt;commit&gt;") the SDK appends while keeping a pre-release suffix,
    /// so nightly builds stay identifiable in the settings page.
    /// </summary>
    internal static string FormatDisplay(string? informationalVersion, JoruvoVersion fallback)
    {
        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
            var display = (plus >= 0 ? informationalVersion[..plus] : informationalVersion).Trim();
            if (display.Length > 0)
            {
                return display;
            }
        }

        return fallback.ToString();
    }

    private static JoruvoVersion Resolve()
    {
        if (JoruvoVersion.TryParse(InformationalVersionText, out var version))
        {
            return version;
        }

        return JoruvoVersion.TryParse(typeof(AppVersion).Assembly.GetName().Version?.ToString(), out var fallback)
            ? fallback
            : new JoruvoVersion(0, 0, 0);
    }
}
