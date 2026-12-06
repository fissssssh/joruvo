using Joruvo.Keymap;

namespace Joruvo.Keymap.Tests;

public sealed class KeymapNamesTests
{
    [Theory]
    [InlineData("LShift", "LeftShift")]
    [InlineData("RShift", "RightShift")]
    [InlineData("LCtrl", "LeftCtrl")]
    [InlineData("RCtrl", "RightCtrl")]
    [InlineData("LAlt", "LeftAlt")]
    [InlineData("RAlt", "RightAlt")]
    [InlineData("LWin", "LeftWin")]
    [InlineData("RWin", "RightWin")]
    [InlineData("ShiftLeft", "LeftShift")]
    public void CommonModifierShorthand_ResolvesToThePhysicalKey(string alias, string canonical)
    {
        Assert.True(KeymapNames.TryParse(alias, out var actual), "unknown alias " + alias);
        Assert.True(KeymapNames.TryParse(canonical, out var expected), "unknown key " + canonical);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ImeProcessKey_HasNoTriggerName()
    {
        // Trigger recording must resolve the physical key before calling Describe; if that ever
        // regresses, 0xE5 should not silently become a friendly key name.
        Assert.Equal("VK:0xE5", KeymapNames.Describe(0xE5));
    }
}
