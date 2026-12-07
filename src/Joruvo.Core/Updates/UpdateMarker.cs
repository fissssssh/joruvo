using System.Text.RegularExpressions;

namespace Joruvo.Core.Updates;

/// <summary>
/// Reads the machine-readable update policy from a GitHub release body:
/// <c>&lt;!-- joruvo:update minimum=0.7.0 severity=security --&gt;</c>. The comment is invisible in
/// rendered release notes and is removed from the notes shown in the app.
/// </summary>
internal static class UpdateMarker
{
    private static readonly Regex MarkerPattern = new(
        @"<!--\s*joruvo:update(?<args>.*?)-->",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

    public static (UpdateSeverity Severity, JoruvoVersion? MinimumVersion, string Notes) Parse(
        string? releaseBody,
        JoruvoVersion releaseVersion)
    {
        var notes = releaseBody ?? string.Empty;
        var severity = UpdateSeverity.Normal;
        JoruvoVersion? minimumVersion = null;

        var match = MarkerPattern.Match(notes);
        if (!match.Success)
        {
            return (severity, null, notes.Trim());
        }

        var arguments = match.Groups["args"].Value;
        foreach (var token in arguments.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = token.IndexOf('=');
            if (separator <= 0 || separator == token.Length - 1)
            {
                continue;
            }

            var key = token[..separator];
            var value = token[(separator + 1)..].Trim('"', '\'');

            if (key.Equals("severity", StringComparison.OrdinalIgnoreCase) &&
                value.Equals("security", StringComparison.OrdinalIgnoreCase))
            {
                severity = UpdateSeverity.Security;
            }
            else if (key.Equals("minimum", StringComparison.OrdinalIgnoreCase) &&
                     JoruvoVersion.TryParse(value, out var parsed) &&
                     parsed <= releaseVersion)
            {
                // A minimum above the release itself would force users to a version that does not
                // exist yet, so it is ignored.
                minimumVersion = parsed;
            }
        }

        notes = MarkerPattern.Replace(notes, string.Empty, count: 1).Trim();
        return (severity, minimumVersion, notes);
    }
}
