using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Joruvo.App;

/// <summary>
/// Child HWND used by <see cref="Media.SwapChainVideoPresenter"/>. WPF cannot draw over a hosted
/// native window ("airspace"), so the element stays in the visual tree and the native window itself
/// is hidden while a WPF overlay (loading/help/log/error) is visible. Mouse and keyboard input stay
/// with the WPF window: hit testing returns HTTRANSPARENT and focus is bounced back to the parent.
/// </summary>
public sealed class VideoHost : HwndHost
{
    private const string WindowClassName = "JoruvoVideoHost";
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipSiblings = 0x04000000;
    private const int WsClipChildren = 0x02000000;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExTransparent = 0x00000020;
    private const int WmSetFocus = 0x0007;
    private const int WmPaint = 0x000F;
    private const int WmEraseBkgnd = 0x0014;
    private const int WmMouseActivate = 0x0021;
    private const int WmNcHitTest = 0x0084;
    private const int WmSize = 0x0005;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmChar = 0x0102;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int WmSysChar = 0x0106;
    private const int WmImeStartComposition = 0x010D;
    private const int WmImeEndComposition = 0x010E;
    private const int WmImeComposition = 0x010F;
    private const int WmImeSetContext = 0x0281;
    private const int WmImeNotify = 0x0282;
    private const int WmImeChar = 0x0286;
    private const int WmImeRequest = 0x0288;
    private const int HtTransparent = -1;
    private const int MaNoActivate = 3;
    private const int GwlpUserData = -21;
    private const int IdcArrow = 32512;

    private static readonly WndProcDelegate StaticWndProc = VideoHostWndProc;
    private static int _windowClassRegistered;

    private IntPtr _handle;
    private GCHandle _selfHandle;

    /// <summary>Native child window handle, or zero before the element is rendered.</summary>
    public IntPtr WindowHandle => _handle;

    /// <summary>Raised on the UI thread after the child HWND was created.</summary>
    public event Action<IntPtr>? WindowCreated;

    /// <summary>Raised on the UI thread before the child HWND is destroyed.</summary>
    public event Action? WindowDestroyed;

    /// <summary>Physical-pixel client size of the child window.</summary>
    public event Action<int, int>? ClientSizeChanged;

    /// <summary>Current physical-pixel client size (zero when the window does not exist).</summary>
    public (int Width, int Height) GetClientSize()
    {
        if (_handle == IntPtr.Zero)
        {
            return (0, 0);
        }

        return !GetClientRect(_handle, out var rect) ? (0, 0) : (rect.Right - rect.Left, rect.Bottom - rect.Top);
    }

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        EnsureWindowClass();

        _handle = CreateWindowEx(
            WsExNoActivate | WsExTransparent,
            WindowClassName,
            string.Empty,
            WsChild | WsVisible | WsClipSiblings | WsClipChildren,
            0,
            0,
            0,
            0,
            hwndParent.Handle,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);

        if (_handle == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to create the video host window.");
        }

        _selfHandle = GCHandle.Alloc(this);
        SetWindowLongPtr(_handle, GwlpUserData, GCHandle.ToIntPtr(_selfHandle));

        WindowCreated?.Invoke(_handle);
        RaiseClientSize();
        return new HandleRef(this, _handle);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        WindowDestroyed?.Invoke();

        if (_selfHandle.IsAllocated)
        {
            SetWindowLongPtr(hwnd.Handle, GwlpUserData, IntPtr.Zero);
            _selfHandle.Free();
        }

        _handle = IntPtr.Zero;
        if (hwnd.Handle != IntPtr.Zero)
        {
            DestroyWindow(hwnd.Handle);
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        RaiseClientSize();
    }

    private void RaiseClientSize()
    {
        var (width, height) = GetClientSize();
        if (width > 0 && height > 0)
        {
            ClientSizeChanged?.Invoke(width, height);
        }
    }

    private static void EnsureWindowClass()
    {
        if (Interlocked.Exchange(ref _windowClassRegistered, 1) != 0)
        {
            return;
        }

        var windowClass = new WindowClassEx
        {
            Size = Marshal.SizeOf<WindowClassEx>(),
            Style = 0,
            WndProc = StaticWndProc,
            ClsExtra = 0,
            WndExtra = 0,
            Instance = IntPtr.Zero,
            Icon = IntPtr.Zero,
            Cursor = LoadCursor(IntPtr.Zero, (IntPtr)IdcArrow),
            Background = IntPtr.Zero,
            MenuName = null,
            ClassName = WindowClassName,
        };

        if (RegisterClassEx(ref windowClass) == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Failed to register the video host window class.");
        }
    }

    private static IntPtr VideoHostWndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WmNcHitTest:
                return (IntPtr)HtTransparent;
            case WmMouseActivate:
                return (IntPtr)MaNoActivate;
            case WmSetFocus:
                SetFocus(GetParent(hwnd));
                return IntPtr.Zero;
            case WmEraseBkgnd:
                return (IntPtr)1;
            case WmPaint:
                ValidateRect(hwnd, IntPtr.Zero);
                return IntPtr.Zero;
            case WmKeyDown:
            case WmKeyUp:
            case WmChar:
            case WmSysKeyDown:
            case WmSysKeyUp:
            case WmSysChar:
                // The child never expects input, but if Windows gives it focus anyway (HwndHost
                // activation, IME quirks) forward the keys so the WPF window still sees them.
                PostMessage(GetParent(hwnd), message, wParam, lParam);
                return IntPtr.Zero;
            case WmImeStartComposition:
            case WmImeEndComposition:
            case WmImeComposition:
            case WmImeSetContext:
            case WmImeNotify:
            case WmImeChar:
            case WmImeRequest:
                // The video surface must never show an IME composition/candidate UI. The mirror
                // window gets Raw Input keyboard reports for the keymap.
                return IntPtr.Zero;
            case WmSize:
                if (FromHandle(hwnd) is { } host)
                {
                    host.RaiseClientSize();
                }

                break;
        }

        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    private static VideoHost? FromHandle(IntPtr hwnd)
    {
        var pointer = GetWindowLongPtr(hwnd, GwlpUserData);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        return GCHandle.FromIntPtr(pointer).Target as VideoHost;
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClassEx
    {
        public int Size;
        public int Style;
        [MarshalAs(UnmanagedType.FunctionPtr)]
        public WndProcDelegate WndProc;
        public int ClsExtra;
        public int WndExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string? ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int exStyle,
        string className,
        string windowName,
        int style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WindowClassEx windowClass);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr cursorName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
}
