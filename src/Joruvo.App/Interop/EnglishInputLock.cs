using System.Runtime.InteropServices;

namespace Joruvo.App.Interop;

/// <summary>
/// Keeps the mirror window on an English keyboard layout while it owns input. The window already
/// detaches its IME context, but some TSF IMEs (notably Chinese/Japanese/Korean IMEs) still show
/// their floating status or candidate window over the video. Switching the UI thread to an
/// installed English layout suppresses that UI without changing the layout of other applications.
/// <para>
/// The layout is restored as soon as the mirror window loses activation, so owned dialogs (send
/// text, keymap editor) keep the user's normal IME for Chinese/Japanese/Korean input.
/// </para>
/// </summary>
internal static class EnglishInputLock
{
    private const int LangEnglish = 0x09;
    private const int LangEnglishUnitedStates = 0x0409;

    private static IntPtr _savedLayout;
    private static bool _locked;
    private static bool _activatedLogged;
    private static bool _unavailableLogged;

    /// <summary>True when the low word of the layout handle names an English language.</summary>
    public static bool IsEnglishLayout(IntPtr layout)
    {
        if (layout == IntPtr.Zero)
        {
            return false;
        }

        var language = (int)(layout.ToInt64() & 0xFFFF);
        return (language & 0x3FF) == LangEnglish;
    }

    /// <summary>Picks an installed English layout, preferring en-US.</summary>
    public static IntPtr FindEnglishLayout(IReadOnlyList<IntPtr> layouts)
    {
        ArgumentNullException.ThrowIfNull(layouts);
        var fallback = IntPtr.Zero;
        foreach (var layout in layouts)
        {
            if (!IsEnglishLayout(layout))
            {
                continue;
            }

            if ((layout.ToInt64() & 0xFFFF) == LangEnglishUnitedStates)
            {
                return layout;
            }

            if (fallback == IntPtr.Zero)
            {
                fallback = layout;
            }
        }

        return fallback;
    }

    /// <summary>
    /// Locks the calling (UI) thread to an English layout. The previous layout is remembered once
    /// and restored by <see cref="Restore"/>. Calling this repeatedly, or after the user switches
    /// the layout back with Alt+Shift, re-applies English without replacing the remembered layout.
    /// </summary>
    public static void Ensure(Action<string>? log = null)
    {
        var current = GetKeyboardLayout(GetCurrentThreadId());
        if (_locked)
        {
            if (!IsEnglishLayout(current))
            {
                ActivateEnglish(log);
            }

            return;
        }

        _savedLayout = current;
        _locked = true;
        if (IsEnglishLayout(current))
        {
            return;
        }

        if (!ActivateEnglish(log))
        {
            _locked = false;
            _savedLayout = IntPtr.Zero;
        }
    }

    /// <summary>Restores the layout that was active before the mirror window took input.</summary>
    public static void Restore()
    {
        if (!_locked)
        {
            return;
        }

        _locked = false;
        var saved = _savedLayout;
        _savedLayout = IntPtr.Zero;
        if (saved == IntPtr.Zero)
        {
            return;
        }

        var current = GetKeyboardLayout(GetCurrentThreadId());
        if (current != saved)
        {
            ActivateKeyboardLayout(saved, 0);
        }
    }

    private static bool ActivateEnglish(Action<string>? log)
    {
        var english = FindEnglishLayout(GetInstalledLayouts());
        if (english == IntPtr.Zero)
        {
            if (!_unavailableLogged)
            {
                _unavailableLogged = true;
                log?.Invoke("input: 未安装英文键盘布局，无法锁定英文输入法（可在 Windows 设置中添加）");
            }

            return false;
        }

        if (ActivateKeyboardLayout(english, 0) == IntPtr.Zero)
        {
            if (!_unavailableLogged)
            {
                _unavailableLogged = true;
                log?.Invoke("input: 英文键盘布局切换失败，输入法窗口可能仍会出现");
            }

            return false;
        }

        if (!_activatedLogged)
        {
            _activatedLogged = true;
            log?.Invoke("input: 投屏窗口已锁定英文键盘布局");
        }

        return true;
    }

    private static IntPtr[] GetInstalledLayouts()
    {
        var count = GetKeyboardLayoutList(0, null);
        if (count <= 0)
        {
            return [];
        }

        var layouts = new IntPtr[count];
        var read = GetKeyboardLayoutList(count, layouts);
        return read <= 0 ? [] : layouts[..Math.Min(read, count)];
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    private static extern int GetKeyboardLayoutList(int nBuff, [Out] IntPtr[]? lpList);

    [DllImport("user32.dll")]
    private static extern IntPtr ActivateKeyboardLayout(IntPtr layout, uint flags);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
}
