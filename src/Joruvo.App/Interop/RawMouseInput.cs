using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Joruvo.App.Interop;

/// <summary>
/// Raw Input (WM_INPUT) mouse deltas for keymap look. Raw input is not affected by Windows pointer
/// acceleration or pointer ballistics, and it keeps producing relative movement at the screen edge.
/// Buttons continue to arrive through WPF so they are never injected twice.
/// </summary>
internal sealed class RawMouseInput : IDisposable
{
    private const int WmInput = 0x00FF;
    private const uint RidInput = 0x10000003;
    private const uint RidevRemove = 0x00000001;
    private const ushort MouseMoveAbsolute = 0x0001;

    private readonly HwndSource _source;
    private readonly IntPtr _windowHandle;
    private readonly HwndSourceHook _hook;
    private bool _disposed;
    private int _events;

    public RawMouseInput(HwndSource source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _windowHandle = source.Handle;
        _hook = OnMessage;
        _source.AddHook(_hook);

        var devices = new[]
        {
            new RawInputDevice
            {
                UsagePage = 0x01,
                Usage = 0x02,
                Flags = 0,
                Target = _windowHandle,
            },
        };

        if (!RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "RegisterRawInputDevices failed.");
        }
    }

    public event Action<int, int>? MouseMoved;

    /// <summary>Diagnostic callback for the first raw events (usually not set).</summary>
    public Action<string>? Log { get; set; }

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmInput)
        {
            ProcessInput(lParam);
        }

        return IntPtr.Zero;
    }

    private void ProcessInput(IntPtr rawInputHandle)
    {
        var headerSize = (uint)Marshal.SizeOf<RawInputHeader>();
        uint size = 0;
        var query = GetRawInputData(rawInputHandle, RidInput, IntPtr.Zero, ref size, headerSize);
        if (query != 0 || size == 0)
        {
            return;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            var read = GetRawInputData(rawInputHandle, RidInput, buffer, ref size, headerSize);
            if (read == uint.MaxValue)
            {
                return;
            }

            var input = Marshal.PtrToStructure<RawInput>(buffer);
            if (input.Header.Type != 0)
            {
                return; // RIM_TYPEMOUSE
            }

            var mouse = input.Mouse;
            if (_events == 0 && (mouse.LastX != 0 || mouse.LastY != 0))
            {
                _events = 1;
                Log?.Invoke($"raw: relative deltas active (first dx={mouse.LastX} dy={mouse.LastY})");
            }

            if ((mouse.Flags & MouseMoveAbsolute) == 0 && (mouse.LastX != 0 || mouse.LastY != 0))
            {
                MouseMoved?.Invoke(mouse.LastX, mouse.LastY);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Confines the host cursor to the mirror window while the camera look is active.</summary>
    public static void ClipToClient(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero || !GetClientRect(windowHandle, out var client))
        {
            return;
        }

        var topLeft = new NativePoint();
        var bottomRight = new NativePoint { X = client.Right, Y = client.Bottom };
        if (!ClientToScreen(windowHandle, ref topLeft) || !ClientToScreen(windowHandle, ref bottomRight))
        {
            return;
        }

        var rect = new NativeRect
        {
            Left = topLeft.X,
            Top = topLeft.Y,
            Right = bottomRight.X,
            Bottom = bottomRight.Y,
        };

        ClipCursor(ref rect);
    }

    public static void ReleaseClip()
    {
        ClipCursor(IntPtr.Zero);
    }

    /// <summary>Moves the cursor to a client-area point (physical pixels).</summary>
    public static void MoveCursorToClient(IntPtr windowHandle, int x, int y)
    {
        if (windowHandle == IntPtr.Zero)
        {
            return;
        }

        var point = new NativePoint { X = x, Y = y };
        if (ClientToScreen(windowHandle, ref point))
        {
            SetCursorPos(point.X, point.Y);
        }
    }

    /// <summary>Puts the cursor back at the center of the client area (raw look has no absolute position).</summary>
    public static void Recenter(IntPtr windowHandle)
    {
        if (windowHandle == IntPtr.Zero || !GetClientRect(windowHandle, out var client))
        {
            return;
        }

        var point = new NativePoint
        {
            X = (client.Right - client.Left) / 2,
            Y = (client.Bottom - client.Top) / 2,
        };

        if (ClientToScreen(windowHandle, ref point))
        {
            SetCursorPos(point.X, point.Y);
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
            new RawInputDevice
            {
                UsagePage = 0x01,
                Usage = 0x02,
                Flags = RidevRemove,
                Target = IntPtr.Zero,
            },
        };

        RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RawInputDevice>());
        ReleaseClip();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public IntPtr Device;
        public IntPtr WParam;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct RawMouse
    {
        [FieldOffset(0)]
        public ushort Flags;

        [FieldOffset(4)]
        public ushort ButtonFlags;

        [FieldOffset(6)]
        public ushort ButtonData;

        [FieldOffset(8)]
        public uint RawButtons;

        [FieldOffset(12)]
        public int LastX;

        [FieldOffset(16)]
        public int LastY;

        [FieldOffset(20)]
        public uint ExtraInformation;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInput
    {
        public RawInputHeader Header;
        public RawMouse Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(
        [In] RawInputDevice[] devices,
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
    private static extern bool ClipCursor(ref NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool ClipCursor(IntPtr rect);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr window, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr window, ref NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);
}
