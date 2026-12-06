using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Core.Tests;

public sealed class AndroidKeyMapTests
{
    [Theory]
    [InlineData(VirtualKeys.A, AndroidKeyCode.A)]
    [InlineData(VirtualKeys.C, AndroidKeyCode.C)]
    [InlineData(VirtualKeys.X, AndroidKeyCode.X)]
    [InlineData(VirtualKeys.Z, AndroidKeyCode.Z)]
    [InlineData(VirtualKeys.Digit0, AndroidKeyCode.Digit0)]
    [InlineData(VirtualKeys.Digit9, AndroidKeyCode.Digit9)]
    [InlineData(VirtualKeys.Numpad0, AndroidKeyCode.Numpad0)]
    [InlineData(VirtualKeys.Numpad9, AndroidKeyCode.Numpad9)]
    [InlineData(VirtualKeys.F1, AndroidKeyCode.F1)]
    [InlineData(VirtualKeys.F12, AndroidKeyCode.F12)]
    [InlineData(VirtualKeys.Left, AndroidKeyCode.DpadLeft)]
    [InlineData(VirtualKeys.Up, AndroidKeyCode.DpadUp)]
    [InlineData(VirtualKeys.Right, AndroidKeyCode.DpadRight)]
    [InlineData(VirtualKeys.Down, AndroidKeyCode.DpadDown)]
    [InlineData(VirtualKeys.Enter, AndroidKeyCode.Enter)]
    [InlineData(VirtualKeys.Back, AndroidKeyCode.Del)]
    [InlineData(VirtualKeys.Escape, AndroidKeyCode.Escape)]
    [InlineData(VirtualKeys.Tab, AndroidKeyCode.Tab)]
    [InlineData(VirtualKeys.Space, AndroidKeyCode.Space)]
    [InlineData(VirtualKeys.Delete, AndroidKeyCode.ForwardDel)]
    [InlineData(VirtualKeys.Home, AndroidKeyCode.MoveHome)]
    [InlineData(VirtualKeys.End, AndroidKeyCode.MoveEnd)]
    [InlineData(VirtualKeys.PageUp, AndroidKeyCode.PageUp)]
    [InlineData(VirtualKeys.PageDown, AndroidKeyCode.PageDown)]
    [InlineData(VirtualKeys.Semicolon, AndroidKeyCode.Semicolon)]
    [InlineData(VirtualKeys.Minus, AndroidKeyCode.Minus)]
    [InlineData(VirtualKeys.LeftBracket, AndroidKeyCode.LeftBracket)]
    [InlineData(VirtualKeys.LeftShift, AndroidKeyCode.ShiftLeft)]
    [InlineData(VirtualKeys.RightControl, AndroidKeyCode.CtrlRight)]
    [InlineData(VirtualKeys.LeftWin, AndroidKeyCode.MetaLeft)]
    public void MapsVirtualKeys(int virtualKey, int expected)
    {
        Assert.True(AndroidKeyMap.TryGetKeyCode(virtualKey, out var actual));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void AndroidKeyCode_NamesIncludeClipboardKeys()
    {
        Assert.True(AndroidKeyCode.TryParse("CUT", out var cut));
        Assert.True(AndroidKeyCode.TryParse("COPY", out var copy));
        Assert.True(AndroidKeyCode.TryParse("PASTE", out var paste));
        Assert.Equal(277, cut);
        Assert.Equal(278, copy);
        Assert.Equal(279, paste);
    }

    [Fact]
    public void UnknownKey_IsNotMapped()
    {
        Assert.False(AndroidKeyMap.TryGetKeyCode(0xFE, out _));
    }

    [Fact]
    public void Modifiers_ProduceGenericAndLeftMetaBits()
    {
        var meta = AndroidKeyMap.MetaFromModifiers(shift: true, control: true, alt: false, windows: false);

        Assert.True(meta.HasFlag(MetaState.ShiftOn));
        Assert.True(meta.HasFlag(MetaState.ShiftLeftOn));
        Assert.True(meta.HasFlag(MetaState.CtrlOn));
        Assert.True(meta.HasFlag(MetaState.CtrlLeftOn));
        Assert.False(meta.HasFlag(MetaState.AltOn));
        Assert.Equal(MetaState.None, AndroidKeyMap.MetaFromModifiers(false, false, false, false));
    }

    [Theory]
    [InlineData(VirtualKeys.Shift)]
    [InlineData(VirtualKeys.LeftControl)]
    [InlineData(VirtualKeys.RightAlt)]
    [InlineData(VirtualKeys.RightWin)]
    public void ModifierKeys_AreRecognized(int virtualKey)
    {
        Assert.True(AndroidKeyMap.IsModifier(virtualKey));
    }

    [Fact]
    public void LetterIsNotAModifier()
    {
        Assert.False(AndroidKeyMap.IsModifier(VirtualKeys.A));
    }
}
