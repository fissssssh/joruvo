using System.Runtime.InteropServices;

namespace Joruvo.App.Interop;

/// <summary>
/// Per-window IME control for the mirror window. Game key mapping must receive raw WM_KEYDOWN
/// events even when the user has a Chinese/Japanese/Korean IME selected: an IME context on the
/// mirror HWND would turn letter keys into composition text first, so WPF only reported
/// <see cref="System.Windows.Input.Key.ImeProcessed"/> (or nothing at all) and the keymap never
/// saw the trigger. Detaching the context keeps IME composition available in other windows
/// (notably <see cref="TextInputWindow"/>, which still needs it for typing Chinese text).
/// </summary>
internal static class ImeInterop
{
    /// <summary>VK_PROCESSKEY: Windows replaces the key with this sentinel after an IME processed it.</summary>
    public const int VkProcessKey = 0xE5;

    [DllImport("imm32.dll", SetLastError = false)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ImmAssociateContextEx(IntPtr hWnd, IntPtr hIMC, uint dwFlags);

    [DllImport("imm32.dll")]
    private static extern IntPtr ImmAssociateContext(IntPtr hWnd, IntPtr hIMC);

    [DllImport("imm32.dll")]
    private static extern uint ImmGetVirtualKey(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint code, uint mapType);

    /// <summary>
    /// Removes the IME context from one window so its keys arrive as ordinary WM_KEYDOWN
    /// messages (and are therefore visible to WPF's KeyDown/PreviewKeyDown). Returns false when
    /// the window is invalid or already has no context; callers can treat that as "leave it".
    /// </summary>
    public static bool DisableForWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            // hIMC = NULL with no flags detaches the window's IME context. Keys then bypass the
            // IME and reach the window procedure directly.
            return ImmAssociateContextEx(hWnd, IntPtr.Zero, 0);
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    /// Temporarily detaches the window's IME context and returns the previous HIMC so it can be
    /// restored exactly with <see cref="AttachForWindow"/>. Used by trigger recording, which must
    /// not compose Chinese text but should leave the editor's name/comment boxes IME-capable
    /// immediately afterwards.
    /// </summary>
    public static IntPtr DetachForWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        try
        {
            return ImmAssociateContext(hWnd, IntPtr.Zero);
        }
        catch (DllNotFoundException)
        {
            return IntPtr.Zero;
        }
        catch (EntryPointNotFoundException)
        {
            return IntPtr.Zero;
        }
    }

    /// <summary>Re-associates the exact HIMC returned by <see cref="DetachForWindow"/>.</summary>
    public static void AttachForWindow(IntPtr hWnd, IntPtr context)
    {
        if (hWnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            ImmAssociateContext(hWnd, context);
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    /// <summary>
    /// Recovers the physical virtual-key code from a window whose WM_KEYDOWN was rewritten to
    /// <see cref="VkProcessKey"/> by a legacy IMM32 IME. Must be called before TranslateMessage;
    /// WPF's <c>ComponentDispatcher.ThreadPreprocessMessage</c> provides exactly that timing.
    /// Falls back to the scan code for IMEs that only set the sentinel.
    /// </summary>
    public static int ResolveProcessKey(IntPtr hWnd, long lParam)
    {
        try
        {
            var key = (int)ImmGetVirtualKey(hWnd);
            if (key != 0 && key != VkProcessKey)
            {
                return key;
            }

            // Bits 16-23 of lParam hold the scan code. MAPVK_VSC_TO_VK_EX (3) keeps the
            // left/right variants (Shift/Ctrl/Alt) intact.
            var scan = (uint)((lParam >> 16) & 0xFF);
            if (scan != 0)
            {
                var mapped = (int)MapVirtualKey(scan, 3);
                if (mapped != 0 && mapped != VkProcessKey)
                {
                    return mapped;
                }
            }
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }

        return 0;
    }
}
