using System.Text.Json;
using Joruvo.Input;

namespace Joruvo.Keymap;

/// <summary>One other button that already owns a trigger the editor is trying to assign.</summary>
public sealed record KeymapTriggerConflict(KeymapBinding Binding, IReadOnlyList<string> Triggers);

/// <summary>
/// Immediate duplicate-trigger detection for the in-place editor. It mirrors the compiler rule
/// "one trigger per when scope" without requiring a full profile compile, so recording a key
/// can warn the user before the save step. The helper works on the raw editor DTOs (including
/// joystick <c>directions</c>) and canonicalises key aliases such as <c>KeyF</c>/<c>F</c>.
/// </summary>
public static class KeymapTriggerConflicts
{
    /// <summary>
    /// Finds buttons that already use one of <paramref name="candidate"/>'s triggers in the same
    /// condition scope. When <paramref name="prospectiveTrigger"/> is provided it replaces the
    /// candidate's current trigger list (used while a key is being recorded).
    /// </summary>
    public static IReadOnlyList<KeymapTriggerConflict> Find(
        IReadOnlyList<KeymapBinding> bindings,
        KeymapBinding candidate,
        string? prospectiveTrigger = null)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(candidate);

        var candidateTriggers = prospectiveTrigger is null
            ? EnumerateTriggers(candidate).Select(item => item.Code).ToHashSet()
            : ParseTriggers([prospectiveTrigger]).Select(item => item.Code).ToHashSet();
        if (candidateTriggers.Count == 0)
        {
            return [];
        }

        var scope = ScopeOf(candidate);
        var conflicts = new List<KeymapTriggerConflict>();
        foreach (var binding in bindings)
        {
            if (ReferenceEquals(binding, candidate) || ScopeOf(binding) != scope)
            {
                continue;
            }

            var matches = EnumerateTriggers(binding)
                .Where(trigger => candidateTriggers.Contains(trigger.Code))
                .Select(trigger => trigger.Display)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (matches.Count > 0)
            {
                conflicts.Add(new KeymapTriggerConflict(binding, matches));
            }
        }

        return conflicts;
    }

    private static IEnumerable<Trigger> EnumerateTriggers(KeymapBinding binding)
    {
        var type = binding.Type?.Trim().ToLowerInvariant();
        if (type == "joystick")
        {
            if (binding.Directions is { } directions)
            {
                foreach (var value in directions.Values)
                {
                    foreach (var trigger in ParseTriggers([value]))
                    {
                        yield return trigger;
                    }
                }
            }

            yield break;
        }

        var names = new List<string>();
        if (binding.Keys is { Count: > 0 } keys)
        {
            names.AddRange(keys);
        }

        if (!string.IsNullOrWhiteSpace(binding.Key))
        {
            names.Add(binding.Key);
        }

        // The compiler treats a string keycode as a trigger for every non-key action; for
        // type=key it is the Android key to inject, not a trigger.
        if (type != "key" && binding.AndroidKey is { ValueKind: JsonValueKind.String } androidKey)
        {
            names.Add(androidKey.GetString() ?? string.Empty);
        }

        foreach (var trigger in ParseTriggers(names))
        {
            yield return trigger;
        }
    }

    private static IEnumerable<Trigger> ParseTriggers(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (KeymapNames.TryParseKeyCode(name, out var virtualKey, out var mouseButton))
            {
                yield return new Trigger(new TriggerCode(virtualKey, mouseButton),
                    KeymapNames.DescribeKeyCode(virtualKey, mouseButton));
            }
        }
    }

    private static string ScopeOf(KeymapBinding binding) => NormalizeWhen(binding.When);

    private static string NormalizeWhen(string? when) => string.IsNullOrWhiteSpace(when)
        ? string.Empty
        : string.Join(
            '+',
            when.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(part => part.ToLowerInvariant())
                .OrderBy(part => part, StringComparer.Ordinal));

    private readonly record struct TriggerCode(int VirtualKey, PointerButton? MouseButton);

    private readonly record struct Trigger(TriggerCode Code, string Display);
}
