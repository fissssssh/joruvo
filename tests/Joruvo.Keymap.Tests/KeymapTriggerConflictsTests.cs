namespace Joruvo.Keymap.Tests;

public sealed class KeymapTriggerConflictsTests
{
    private static KeymapBinding Binding(
        string? key = null,
        string type = "tap",
        string? when = null,
        IReadOnlyDictionary<string, string>? directions = null) => new()
    {
        Key = key,
        Type = type,
        When = when,
        Directions = directions is null ? null : new Dictionary<string, string>(directions),
    };

    [Fact]
    public void Find_ReportsDuplicateKeyInSameScope()
    {
        var existing = Binding("F");
        var candidate = Binding("F");

        var conflict = Assert.Single(KeymapTriggerConflicts.Find([existing, candidate], candidate));

        Assert.Same(existing, conflict.Binding);
        Assert.Equal(["F"], conflict.Triggers);
    }

    [Fact]
    public void Find_CanonicalisesKeyAliases()
    {
        var keyboard = Binding("F");
        var mouse = Binding("MouseLeft");
        var candidate = new KeymapBinding { Type = "tap", Keys = ["KeyF", "MouseLeft"] };

        var conflicts = KeymapTriggerConflicts.Find([keyboard, mouse, candidate], candidate);

        Assert.Equal(2, conflicts.Count);
        Assert.Contains(conflicts, item => ReferenceEquals(item.Binding, keyboard) && item.Triggers.Contains("F"));
        Assert.Contains(conflicts, item => ReferenceEquals(item.Binding, mouse) && item.Triggers.Contains("MouseLeft"));
    }

    [Fact]
    public void Find_UsesWhenScope()
    {
        var baseBinding = Binding("F");
        var shiftScope = Binding("F", when: "shift");
        var candidate = Binding("F");

        var conflicts = KeymapTriggerConflicts.Find([baseBinding, shiftScope, candidate], candidate);

        var conflict = Assert.Single(conflicts);
        Assert.Same(baseBinding, conflict.Binding);
    }

    [Fact]
    public void Find_TreatsJoystickDirectionsAsTriggers()
    {
        var joystick = Binding(type: "joystick", directions: new Dictionary<string, string>
        {
            ["up"] = "W",
            ["down"] = "S",
            ["left"] = "A",
            ["right"] = "D",
        });
        var candidate = Binding("KeyW");

        var conflict = Assert.Single(KeymapTriggerConflicts.Find([joystick, candidate], candidate));

        Assert.Same(joystick, conflict.Binding);
        Assert.Equal(["W"], conflict.Triggers);
    }

    [Fact]
    public void Find_UsesProspectiveTriggerBeforeWritingIt()
    {
        var existing = Binding("G");
        var candidate = Binding("F");

        // The candidate currently owns F, but the user is recording G.
        var conflict = Assert.Single(
            KeymapTriggerConflicts.Find([existing, candidate], candidate, prospectiveTrigger: "G"));

        Assert.Same(existing, conflict.Binding);
        Assert.Equal(["G"], conflict.Triggers);
    }

    [Fact]
    public void Find_IgnoresTheCandidateItself()
    {
        var candidate = Binding("F");

        Assert.Empty(KeymapTriggerConflicts.Find([candidate], candidate));
        Assert.Empty(KeymapTriggerConflicts.Find([candidate], candidate, prospectiveTrigger: "F"));
    }
}
