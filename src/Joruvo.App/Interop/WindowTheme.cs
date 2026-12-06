using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Joruvo.App.Interop;

/// <summary>Matches the native title bar / window corners to the app's dark theme.</summary>
internal static class WindowTheme
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaUseImmersiveDarkModeLegacy = 19;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private const int DwmwcpRound = 2;

    public static void Apply(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var enabled = 1;
        if (DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref enabled, Marshal.SizeOf<int>()) != 0)
        {
            DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkModeLegacy, ref enabled, Marshal.SizeOf<int>());
        }

        var corners = DwmwcpRound;
        DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref corners, Marshal.SizeOf<int>());

        // Windows 11 lets apps override the accent-colored caption; COLORREF is 0x00BBGGRR.
        // Keep these in sync with Themes/Fluent.xaml (BgDeepBrush / TextBrush / BorderBrush).
        var caption = 0x00120E0B; // #0B0E12
        var text = 0x00FCF8F4;    // #F4F8FC
        var border = 0x00382D24;  // #242D38
        DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref caption, Marshal.SizeOf<int>());
        DwmSetWindowAttribute(handle, DwmwaTextColor, ref text, Marshal.SizeOf<int>());
        DwmSetWindowAttribute(handle, DwmwaBorderColor, ref border, Marshal.SizeOf<int>());
    }

    [DllImport("dwmapi.dll", SetLastError = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
