using Joruvo.Keymap;

namespace Joruvo.App;

/// <summary>Result of applying an edited keymap file to a running mirror.</summary>
public sealed class KeymapApplyOutcome
{
    public KeymapApplyOutcome(bool applied, IReadOnlyList<KeymapIssue> issues)
    {
        Applied = applied;
        Issues = issues;
    }

    public bool Applied { get; }

    public IReadOnlyList<KeymapIssue> Issues { get; }

    public string? Error => Issues
        .FirstOrDefault(issue => issue.Severity == KeymapIssueSeverity.Error)?.Message;
}
