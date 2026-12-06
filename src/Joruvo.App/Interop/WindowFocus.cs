using System.Runtime.InteropServices;

namespace Joruvo.App.Interop;

/// <summary>
/// Native keyboard focus for the mirror/editor HWNDs. The editor is an owned top-level window:
/// <c>Keyboard.Focus</c>/<c>element.Focus()</c> only move WPF's logical keyboard focus, so a TextBox
/// in that window needs its HWND to own the Win32 focus before real keystrokes arrive. The mirror
/// window must get it back when the editor closes.
/// </summary>
internal static class WindowFocus
{
    [DllImport("user32.dll", SetLastError = false)]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = false)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", SetLastError = false)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", SetLastError = false)]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    /// <summary>Foreground window handle, or zero during an activation transition.</summary>
    public static IntPtr ForegroundWindow => GetForegroundWindow();

    /// <summary>Process that owns the foreground window, or zero.</summary>
    public static uint ForegroundProcessId
    {
        get
        {
            var foreground = GetForegroundWindow();
            if (foreground == IntPtr.Zero)
            {
                return 0;
            }

            GetWindowThreadProcessId(foreground, out var processId);
            return processId;
        }
    }

    /// <summary>Brings the mirror window back to the foreground (used when the editor closes).</summary>
    public static void Activate(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            SetForegroundWindow(hWnd);
        }
        catch (DllNotFoundException)
        {
        }
        catch (EntryPointNotFoundException)
        {
        }
    }

    /// <summary>Gives the HWND keyboard focus (no activation); ignores a stale handle.</summary>
    public static bool Set(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return SetFocus(hWnd) != IntPtr.Zero || GetFocus() == hWnd;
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

    [DllImport("user32.dll", SetLastError = false)]
    private static extern IntPtr GetFocus();
}
