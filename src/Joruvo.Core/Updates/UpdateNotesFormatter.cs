using System.Text;
using System.Text.RegularExpressions;

namespace Joruvo.Core.Updates;

/// <summary>
/// Turns the common subset of GitHub release Markdown into readable plain text for the update
/// window. The full Markdown stays available on the release page; this only removes syntax that
/// would otherwise appear as literal characters in a TextBlock.
/// </summary>
internal static class UpdateNotesFormatter
{
    private static readonly Regex HtmlCommentPattern = new(
        @"<!--.*?-->",
        RegexOptions.Singleline | RegexOptions.CultureInvariant);

    private static readonly Regex HeadingPattern = new(
        @"^#{1,6}\s+",
        RegexOptions.CultureInvariant);

    private static readonly Regex ImagePattern = new(
        @"!\[(?<text>[^\]]*)\]\([^)]*\)",
        RegexOptions.CultureInvariant);

    private static readonly Regex LinkPattern = new(
        @"\[(?<text>[^\]]+)\]\([^)]*\)",
        RegexOptions.CultureInvariant);

    private static readonly Regex HtmlTagPattern = new(
        @"<[^>]+>",
        RegexOptions.CultureInvariant);

    private static readonly Regex TableSeparatorPattern = new(
        @"^\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?$",
        RegexOptions.CultureInvariant);

    public static string ToDisplayText(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        var text = HtmlCommentPattern
            .Replace(markdown, string.Empty)
            .Replace("\r\n", "\n")
            .Replace('\r', '\n');

        var builder = new StringBuilder(text.Length);
        var previousBlank = false;
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd();
            var trimmed = line.TrimStart();
            if (trimmed.Length == 0)
            {
                if (builder.Length > 0 && !previousBlank)
                {
                    builder.AppendLine();
                    previousBlank = true;
                }

                continue;
            }

            previousBlank = false;

            if (trimmed is "---" or "***" or "___")
            {
                continue;
            }

            if (TableSeparatorPattern.IsMatch(trimmed))
            {
                continue;
            }

            if (trimmed.StartsWith('|') && trimmed.EndsWith('|'))
            {
                var cells = trimmed
                    .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                line = string.Join(" · ", cells);
            }
            else
            {
                var heading = HeadingPattern.Match(trimmed);
                if (heading.Success)
                {
                    line = trimmed[heading.Length..];
                }
                else
                {
                    while (trimmed.StartsWith('>'))
                    {
                        trimmed = trimmed[1..].TrimStart();
                    }

                    line = trimmed.StartsWith("- ", StringComparison.Ordinal) ||
                           trimmed.StartsWith("* ", StringComparison.Ordinal) ||
                           trimmed.StartsWith("+ ", StringComparison.Ordinal)
                        ? "• " + trimmed[2..]
                        : trimmed;
                }
            }

            line = line
                .Replace("**", string.Empty, StringComparison.Ordinal)
                .Replace("__", string.Empty, StringComparison.Ordinal)
                .Replace("`", string.Empty, StringComparison.Ordinal);
            line = ImagePattern.Replace(line, match => match.Groups["text"].Value);
            line = LinkPattern.Replace(line, match => match.Groups["text"].Value);
            line = HtmlTagPattern.Replace(line, string.Empty);
            builder.AppendLine(line.TrimEnd());
        }

        return builder.ToString().Trim();
    }
}
