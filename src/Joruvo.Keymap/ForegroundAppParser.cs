using System.Text.RegularExpressions;

namespace Joruvo.Keymap;

/// <summary>
/// Extracts the foreground package from <c>dumpsys window</c>. Android versions differ in which
/// line is present (<c>mCurrentFocus</c>, <c>mFocusedApp</c>, <c>mResumedActivity</c>), so all three
/// are considered; focus wins over the focused app, which wins over the resumed activity.
/// </summary>
public static class ForegroundAppParser
{
    private static readonly Regex FocusRegex = new(
        @"mCurrentFocus=Window\{[^}]*?\s(?<pkg>[A-Za-z0-9_][A-Za-z0-9_.]*)/",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex FocusedAppRegex = new(
        @"mFocusedApp=ActivityRecord\{[^}]*?\s(?<pkg>[A-Za-z0-9_][A-Za-z0-9_.]*)/",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex ResumedRegex = new(
        @"mResumedActivity:\s*ActivityRecord\{[^}]*?\s(?<pkg>[A-Za-z0-9_][A-Za-z0-9_.]*)/",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static string? ParsePackage(string? dumpsysOutput)
    {
        if (string.IsNullOrWhiteSpace(dumpsysOutput))
        {
            return null;
        }

        return FirstValid(FocusRegex.Matches(dumpsysOutput)) ??
               FirstValid(FocusedAppRegex.Matches(dumpsysOutput)) ??
               FirstValid(ResumedRegex.Matches(dumpsysOutput));
    }

    private static string? FirstValid(MatchCollection matches)
    {
        foreach (Match match in matches)
        {
            var package = match.Groups["pkg"].Value;
            if (IsPackageName(package))
            {
                return package;
            }
        }

        return null;
    }

    private static bool IsPackageName(string value)
    {
        return value.Length is >= 3 and <= 200 &&
               value.Contains('.') &&
               !value.Contains('/') &&
               !value.Contains(' ');
    }
}
