using Joruvo.Input;
using Joruvo.Keymap;

namespace Joruvo.App.Tests;

public sealed class KeyCatalogTests
{
    [Theory]
    [InlineData("Escape")]
    [InlineData("Esc")]
    [InlineData("Delete")]
    [InlineData("Del")]
    [InlineData("F1")]
    [InlineData("F2")]
    [InlineData("F3")]
    [InlineData("F11")]
    [InlineData("LeftWin")]
    [InlineData("RWin")]
    public void ReservedKeys_AreRejectedAndNotListed(string name)
    {
        Assert.True(KeyCatalog.IsReserved(name));
        Assert.NotNull(KeyCatalog.ReservedReason(name));
        Assert.DoesNotContain(KeyCatalog.All, entry => KeyCatalog.SameKey(entry.Name, name));
    }

    [Fact]
    public void MouseKeys_AreNotReserved()
    {
        foreach (var entry in KeyCatalog.Mouse)
        {
            Assert.False(KeyCatalog.IsReserved(entry.Name));
            Assert.Null(KeyCatalog.ReservedReason(entry.Name));
            Assert.False(KeyCatalog.IsKeyboard(entry.Name));
        }
    }

    [Fact]
    public void CatalogEntries_ParseAndAreUnique()
    {
        Assert.NotEmpty(KeyCatalog.All);
        Assert.NotEmpty(KeyCatalog.Keyboard);
        Assert.NotEmpty(KeyCatalog.Mouse);

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in KeyCatalog.All)
        {
            Assert.True(
                KeymapNames.TryParseKeyCode(entry.Name, out _, out var mouseButton),
                $"unparseable catalog key: {entry.Name}");
            Assert.Equal(entry.IsMouse, mouseButton is not null);
            Assert.False(string.IsNullOrWhiteSpace(entry.Label));
            Assert.False(string.IsNullOrWhiteSpace(entry.Group));
            Assert.True(names.Add(entry.Name), $"duplicate catalog key: {entry.Name}");
        }

        Assert.Equal(KeyCatalog.All.Count, KeyCatalog.Keyboard.Count + KeyCatalog.Mouse.Count);
        Assert.DoesNotContain(KeyCatalog.Keyboard, entry => entry.IsMouse);
    }

    [Fact]
    public void KeyboardList_ContainsBoostAndDirectionDefaults()
    {
        // The joystick defaults/boost keys must be selectable in the keyboard-only dropdowns.
        foreach (var name in new[] { "W", "A", "S", "D", "KeyW", "LeftShift", "LShift" })
        {
            Assert.Contains(KeyCatalog.Keyboard, entry => KeyCatalog.SameKey(entry.Name, name));
        }
    }

    [Fact]
    public void SameKey_NormalizesAliasesAndModifierSides()
    {
        Assert.True(KeyCatalog.SameKey("KeyW", "W"));
        Assert.True(KeyCatalog.SameKey("LeftShift", "LShift"));
        Assert.True(KeyCatalog.SameKey("Shift", "RightShift"));
        Assert.False(KeyCatalog.SameKey("LeftShift", "RightShift"));
        Assert.True(KeyCatalog.SameKey("MouseLeft", "mouse1"));
        Assert.False(KeyCatalog.SameKey("MouseLeft", "MouseRight"));
        Assert.False(KeyCatalog.SameKey("W", "MouseLeft"));
        Assert.False(KeyCatalog.SameKey(string.Empty, "W"));
    }

    [Fact]
    public void IsKeyboard_RejectsMouseAndUnknownNames()
    {
        Assert.True(KeyCatalog.IsKeyboard("LeftShift"));
        Assert.False(KeyCatalog.IsKeyboard("MouseLeft"));
        Assert.False(KeyCatalog.IsKeyboard("nonsense"));
        Assert.False(KeyCatalog.IsKeyboard(null));
        Assert.Equal(5, KeyCatalog.Mouse.Count);
        Assert.All(KeyCatalog.Mouse, entry => Assert.Equal(KeyCatalog.MouseGroup, entry.Group));
    }
}
