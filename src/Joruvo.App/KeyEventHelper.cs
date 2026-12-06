using System.Windows.Input;

namespace Joruvo.App;

/// <summary>
/// Resolves the physical key behind a WPF <see cref="KeyEventArgs"/>.
/// <see cref="Key.System"/> wraps Alt combinations, <see cref="Key.ImeProcessed"/> hides the
/// physical key behind <see cref="KeyEventArgs.ImeProcessedKey"/> when a TSF IME claims the
/// keystroke, and dead keys use <see cref="KeyEventArgs.DeadCharProcessedKey"/>. Using only
/// <c>e.Key</c> turns all three into virtual key 0/229, which silently breaks keymap triggers
/// (for example Shift as a joystick boost key).
/// </summary>
internal static class KeyEventHelper
{
    public static Key EffectiveKey(KeyEventArgs e) =>
        Resolve(e.Key, e.ImeProcessedKey, e.SystemKey, e.DeadCharProcessedKey);

    /// <summary>Pure resolver so the normalization rules can be unit-tested without an HwndSource.</summary>
    public static Key Resolve(Key key, Key imeProcessedKey, Key systemKey, Key deadCharKey)
    {
        // Alt+key arrives as Key.System; an AltGr/IME combination can then still be ImeProcessed.
        if (key == Key.System)
        {
            key = systemKey;
        }

        if (key == Key.ImeProcessed)
        {
            key = imeProcessedKey;
        }

        if (key == Key.DeadCharProcessed)
        {
            key = deadCharKey;
        }

        // A legacy IMM32 IME can leave the sentinel itself as the "processed" key. Never let
        // VK 0xE5 / Key.None reach the keymap or Android key table; the message-level fallback
        // in MainWindow.OnThreadPreprocessMessage recovers those keys from the scan code.
        return key is Key.ImeProcessed or Key.DeadCharProcessed or Key.System ? Key.None : key;
    }
}
