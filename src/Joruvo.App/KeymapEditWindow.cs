using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Joruvo.App;

/// <summary>
/// Borderless, transparent, owner-tied window that hosts the in-place keymap editor.
/// <para>
/// The editor used to live in a WPF <c>Popup</c>, but WPF caps every Popup at 75% of the monitor
/// area (<c>Popup.RestrictPercentage</c>, applied in <c>PopupRoot.MeasureOverride</c>). In
/// fullscreen the 75% cap clipped the lower part of the editor. An owned window has no such cap,
/// stays above the owner (and therefore above the swap-chain video), and is a normal input window,
/// so text fields and IME work without the Popup focus workarounds.
/// </para>
/// </summary>
public sealed class KeymapEditWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;

    public KeymapEditWindow(KeymapEditLayer layer)
    {
        Layer = layer ?? throw new ArgumentNullException(nameof(layer));

        Title = "Joruvo · 键位编辑";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = true;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = layer;
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>The editor control hosted by this window.</summary>
    public KeymapEditLayer Layer { get; }

    /// <summary>Native handle of the editor window (zero before it is shown).</summary>
    public IntPtr Handle => new WindowInteropHelper(this).Handle;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        // Keep the editor out of Alt-Tab/taskbar (the WPF Popup used WS_EX_TOOLWINDOW too) while
        // remaining a normal, activatable window so its TextBoxes get real keyboard focus.
        var exStyle = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(exStyle | WsExToolWindow));
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
}
