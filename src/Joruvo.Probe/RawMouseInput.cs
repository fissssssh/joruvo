using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Joruvo.Probe;

/// <summary>
/// Minimal Raw Input (WM_INPUT) mouse listener. Raw input bypasses Windows pointer acceleration
/// and keeps producing relative deltas even at the screen edge.
/// </summary>
internal sealed class RawMouseInput : IDisposable
{
    private const int WM_INPUT = 0x00FF;
    private const uint RID_INPUT = 0x10000003;
    private const uint RIDEV_REMOVE = 0x00000001;
    private const ushort MOUSE_MOVE_ABSOLUTE = 0x0001;

    private const ushort RI_MOUSE_LEFT_BUTTON_DOWN = 0x0001;
    private const ushort RI_MOUSE_LEFT_BUTTON_UP = 0x0002;
    private const ushort RI_MOUSE_RIGHT_BUTTON_DOWN = 0x0008;
    private const ushort RI_MOUSE_RIGHT_BUTTON_UP = 0x0010;
    private const ushort RI_MOUSE_MIDDLE_BUTTON_DOWN = 0x0020;
    private const ushort RI_MOUSE_MIDDLE_BUTTON_UP = 0x0040;

    private readonly HwndSource _source;
    private readonly IntPtr _windowHandle;
    private readonly HwndSourceHook _hook;
    private bool _disposed;

    public RawMouseInput(Window window)
    {
        _windowHandle = new WindowInteropHelper(window).Handle;
        if (_windowHandle == IntPtr.Zero)
        {
            throw new InvalidOperationException("The window handle is not created yet.");
        }

        _source = HwndSource.FromHwnd(_windowHandle)
            ?? throw new InvalidOperationException("Could not get the HWND source.");
        _hook = OnMessage;
        _source.AddHook(_hook);

        var devices = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = 0x01,
                usUsage = 0x02,
                dwFlags = 0,
                hwndTarget = _windowHandle,
            },
        };

        if (!RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "RegisterRawInputDevices failed.");
        }
    }

    public event Action<int, int>? MouseMoved;

    public event Action? LeftButtonDown;

    public event Action? LeftButtonUp;

    public event Action? RightButtonDown;

    public event Action? RightButtonUp;

    public event Action? MiddleButtonDown;

    public event Action? MiddleButtonUp;

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WM_INPUT)
        {
            ProcessInput(lParam);
        }

        return IntPtr.Zero;
    }

    private void ProcessInput(IntPtr rawInputHandle)
    {
        var headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        var query = GetRawInputData(rawInputHandle, RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (query != 0 || size == 0)
        {
            return;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            var read = GetRawInputData(rawInputHandle, RID_INPUT, buffer, ref size, headerSize);
            if (read == uint.MaxValue)
            {
                return;
            }

            var input = Marshal.PtrToStructure<RAWINPUT>(buffer);
            if (input.header.dwType != 0)
            {
                return; // RIM_TYPEMOUSE == 0
            }

            var mouse = input.mouse;
            if ((mouse.usFlags & MOUSE_MOVE_ABSOLUTE) == 0 &&
                (mouse.lLastX != 0 || mouse.lLastY != 0))
            {
                MouseMoved?.Invoke(mouse.lLastX, mouse.lLastY);
            }

            var buttons = mouse.usButtonFlags;
            if ((buttons & RI_MOUSE_LEFT_BUTTON_DOWN) != 0)
            {
                LeftButtonDown?.Invoke();
            }

            if ((buttons & RI_MOUSE_LEFT_BUTTON_UP) != 0)
            {
                LeftButtonUp?.Invoke();
            }

            if ((buttons & RI_MOUSE_RIGHT_BUTTON_DOWN) != 0)
            {
                RightButtonDown?.Invoke();
            }

            if ((buttons & RI_MOUSE_RIGHT_BUTTON_UP) != 0)
            {
                RightButtonUp?.Invoke();
            }

            if ((buttons & RI_MOUSE_MIDDLE_BUTTON_DOWN) != 0)
            {
                MiddleButtonDown?.Invoke();
            }

            if ((buttons & RI_MOUSE_MIDDLE_BUTTON_UP) != 0)
            {
                MiddleButtonUp?.Invoke();
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.RemoveHook(_hook);

        var devices = new[]
        {
            new RAWINPUTDEVICE
            {
                usUsagePage = 0x01,
                usUsage = 0x02,
                dwFlags = RIDEV_REMOVE,
                hwndTarget = IntPtr.Zero,
            },
        };

        RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        ClipCursor(IntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTDEVICE
    {
        public ushort usUsagePage;
        public ushort usUsage;
        public uint dwFlags;
        public IntPtr hwndTarget;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUTHEADER
    {
        public uint dwType;
        public uint dwSize;
        public IntPtr hDevice;
        public IntPtr wParam;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct RAWMOUSE
    {
        [FieldOffset(0)]
        public ushort usFlags;

        [FieldOffset(4)]
        public ushort usButtonFlags;

        [FieldOffset(6)]
        public ushort usButtonData;

        [FieldOffset(8)]
        public uint ulRawButtons;

        [FieldOffset(12)]
        public int lLastX;

        [FieldOffset(16)]
        public int lLastY;

        [FieldOffset(20)]
        public uint ulExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RAWINPUT
    {
        public RAWINPUTHEADER header;
        public RAWMOUSE mouse;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        [In] RAWINPUTDEVICE[] devices,
        uint deviceCount,
        uint structureSize);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetRawInputData(
        IntPtr rawInput,
        uint command,
        IntPtr data,
        ref uint size,
        uint headerSize);

    [DllImport("user32.dll")]
    private static extern bool ClipCursor(IntPtr rect);
}

internal static class NativeMethods
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool ClipCursor(ref RECT rect);

    [DllImport("user32.dll")]
    internal static extern bool ClipCursor(IntPtr rect);

    [DllImport("user32.dll")]
    internal static extern bool GetClientRect(IntPtr window, out RECT rect);

    [DllImport("user32.dll")]
    internal static extern bool ClientToScreen(IntPtr window, ref POINT point);

    [DllImport("winmm.dll")]
    internal static extern uint timeBeginPeriod(uint period);

    [DllImport("winmm.dll")]
    internal static extern uint timeEndPeriod(uint period);
}
