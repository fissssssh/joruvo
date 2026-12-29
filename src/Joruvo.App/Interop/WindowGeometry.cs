using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Joruvo.App.Interop;

/// <summary>Client-area sizing helpers for the borderless-video mirror window.</summary>
internal static class WindowGeometry
{
    public const int WmSizing = 0x0214;

    private const int MonitorDefaultToNearest = 2;
    private const int WmszLeft = 1;
    private const int WmszRight = 2;
    private const int WmszTop = 3;
    private const int WmszTopLeft = 4;
    private const int WmszTopRight = 5;
    private const int WmszBottom = 6;
    private const int WmszBottomLeft = 7;
    private const int WmszBottomRight = 8;

    public static WindowFrame GetFrame(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero ||
            !GetWindowRect(hwnd, out var windowRect) ||
            !GetClientRect(hwnd, out var clientRect))
        {
            return default;
        }

        var dpi = VisualTreeHelper.GetDpi(window);
        var width = ((windowRect.Right - windowRect.Left) - clientRect.Right) / dpi.DpiScaleX;
        var height = ((windowRect.Bottom - windowRect.Top) - clientRect.Bottom) / dpi.DpiScaleY;
        return new WindowFrame(Math.Max(0, width), Math.Max(0, height));
    }

    public static Rect GetWorkArea(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return SystemParameters.WorkArea;
        }

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return SystemParameters.WorkArea;
        }

        var dpi = VisualTreeHelper.GetDpi(window);
        return new Rect(
            info.rcWork.Left / dpi.DpiScaleX,
            info.rcWork.Top / dpi.DpiScaleY,
            (info.rcWork.Right - info.rcWork.Left) / dpi.DpiScaleX,
            (info.rcWork.Bottom - info.rcWork.Top) / dpi.DpiScaleY);
    }

    /// <summary>
    /// Sizes the window so its client area is <paramref name="clientWidth"/> ×
    /// <paramref name="clientHeight"/> DIPs. The window frame is accounted for and the result is
    /// centered around the current window center and kept inside the monitor work area.
    /// </summary>
    public static void SetClientSize(Window window, double clientWidth, double clientHeight)
    {
        var frame = GetFrame(window);
        var width = Math.Max(window.MinWidth, clientWidth + frame.Width);
        var height = Math.Max(window.MinHeight, clientHeight + frame.Height);
        var work = GetWorkArea(window);

        var currentWidth = double.IsNaN(window.Width) ? window.ActualWidth : window.Width;
        var currentHeight = double.IsNaN(window.Height) ? window.ActualHeight : window.Height;
        var currentLeft = double.IsNaN(window.Left) ? work.Left + (work.Width - currentWidth) / 2 : window.Left;
        var currentTop = double.IsNaN(window.Top) ? work.Top + (work.Height - currentHeight) / 2 : window.Top;

        var left = currentLeft + (currentWidth - width) / 2;
        var top = currentTop + (currentHeight - height) / 2;

        left = Math.Clamp(left, work.Left, work.Left + Math.Max(0, work.Width - width));
        top = Math.Clamp(top, work.Top, work.Top + Math.Max(0, work.Height - height));

        window.Width = width;
        window.Height = height;
        window.Left = left;
        window.Top = top;
    }

    /// <summary>
    /// Adjusts a WM_SIZING rectangle so the video area keeps <paramref name="aspect"/>.
    /// Returns true when the native rectangle was modified.
    /// </summary>
    public static bool ConstrainAspect(IntPtr hwnd, int edge, IntPtr lParam, double aspect, int dockPixels)
    {
        if (edge is < WmszLeft or > WmszBottomRight ||
            lParam == IntPtr.Zero ||
            aspect <= 0 ||
            double.IsNaN(aspect) ||
            double.IsInfinity(aspect))
        {
            return false;
        }

        if (!GetWindowRect(hwnd, out var currentWindow) || !GetClientRect(hwnd, out var currentClient))
        {
            return false;
        }

        var frameWidth = (currentWindow.Right - currentWindow.Left) - currentClient.Right + dockPixels;
        var frameHeight = (currentWindow.Bottom - currentWindow.Top) - currentClient.Bottom;
        var currentClientWidth = currentWindow.Right - currentWindow.Left - frameWidth;
        var currentClientHeight = currentWindow.Bottom - currentWindow.Top - frameHeight;

        var rect = Marshal.PtrToStructure<NativeRect>(lParam);
        var clientWidth = rect.Right - rect.Left - frameWidth;
        var clientHeight = rect.Bottom - rect.Top - frameHeight;
        if (clientWidth <= 0 || clientHeight <= 0)
        {
            return false;
        }

        bool adjustHeight;
        if (edge is WmszTop or WmszBottom)
        {
            // Dragging a horizontal edge changes height; width must follow.
            adjustHeight = false;
        }
        else if (edge is WmszLeft or WmszRight)
        {
            adjustHeight = true;
        }
        else
        {
            var deltaWidth = Math.Abs(clientWidth - currentClientWidth);
            var deltaHeight = Math.Abs(clientHeight - currentClientHeight);
            adjustHeight = deltaWidth >= deltaHeight;
        }

        if (adjustHeight)
        {
            var newHeight = (int)Math.Round(clientWidth / aspect) + frameHeight;
            if (newHeight <= 0)
            {
                return false;
            }

            if (edge is WmszTop or WmszTopLeft or WmszTopRight)
            {
                rect.Top = rect.Bottom - newHeight;
            }
            else
            {
                rect.Bottom = rect.Top + newHeight;
            }
        }
        else
        {
            var newWidth = (int)Math.Round(clientHeight * aspect) + frameWidth;
            if (newWidth <= 0)
            {
                return false;
            }

            if (edge is WmszLeft or WmszTopLeft or WmszBottomLeft)
            {
                rect.Left = rect.Right - newWidth;
            }
            else
            {
                rect.Right = rect.Left + newWidth;
            }
        }

        Marshal.StructureToPtr(rect, lParam, false);
        return true;
    }

    /// <summary>Full monitor rectangle in physical pixels (includes the taskbar area).</summary>
    public static PixelRect GetMonitorPixelBounds(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            var dpi = VisualTreeHelper.GetDpi(window);
            return new PixelRect(
                0,
                0,
                (int)Math.Round(SystemParameters.PrimaryScreenWidth * dpi.DpiScaleX),
                (int)Math.Round(SystemParameters.PrimaryScreenHeight * dpi.DpiScaleY));
        }

        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            var dpi = VisualTreeHelper.GetDpi(window);
            return new PixelRect(
                0,
                0,
                (int)Math.Round(SystemParameters.PrimaryScreenWidth * dpi.DpiScaleX),
                (int)Math.Round(SystemParameters.PrimaryScreenHeight * dpi.DpiScaleY));
        }

        return new PixelRect(
            info.rcMonitor.Left,
            info.rcMonitor.Top,
            info.rcMonitor.Right - info.rcMonitor.Left,
            info.rcMonitor.Bottom - info.rcMonitor.Top);
    }

    /// <summary>
    /// Moves/sizes the window borderless-fullscreen in physical pixels. WPF width/height are DIPs,
    /// so both are set: the WPF values keep layout consistent and SetWindowPos makes the native
    /// rectangle exact on mixed-DPI setups.
    /// </summary>
    public static void SetWindowPixelBounds(Window window, PixelRect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(window);
        window.Left = bounds.Left / dpi.DpiScaleX;
        window.Top = bounds.Top / dpi.DpiScaleY;
        window.Width = bounds.Width / dpi.DpiScaleX;
        window.Height = bounds.Height / dpi.DpiScaleY;

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetWindowPos(
                hwnd,
                IntPtr.Zero,
                bounds.Left,
                bounds.Top,
                bounds.Width,
                bounds.Height,
                SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
        }
    }

    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }
}

/// <summary>Non-client (frame) size of a window in device-independent pixels.</summary>
internal readonly record struct WindowFrame(double Width, double Height);

/// <summary>Rectangle in physical screen pixels (Win32 coordinates).</summary>
internal readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;

    public int Bottom => Top + Height;
}
