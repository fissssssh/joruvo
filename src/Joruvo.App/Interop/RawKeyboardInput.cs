using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace Joruvo.App.Interop;

/// <summary>
/// Raw Input (WM_INPUT) keyboard reports for the mirror window.
/// <para>
/// WPF/legacy <c>WM_KEYDOWN</c> messages are rewritten or swallowed by TSF/IMM32 IMEs before the
/// application sees them: a Chinese/Japanese/Korean IME can turn WASD into <c>Key.ImeProcessed</c>
/// (or consume the key entirely), which leaves an active keymap with missing triggers and stuck keys.
/// Raw Input is produced from the keyboard driver before IME composition, so the physical key is
/// always available. Registration uses <c>RIDEV_INPUTSINK</c>; the owner filters reports to the
/// foreground mirror window and only injects while keymap keyboard capture is active.
/// </para>
/// </summary>
internal sealed class RawKeyboardInput : IDisposable
{
    private const int WmInput = 0x00FF;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const uint RidInput = 0x10000003;
    private const uint RidevRemove = 0x00000001;
    private const uint RidevInputSink = 0x00000100;
    private const ushort RiKeyBreak = 0x01;
    private const ushort RiKeyE0 = 0x02;
    private const ushort FakeKey = 0xFF;
    private const int VkProcessKey = 0xE5;

    private readonly HwndSource _source;
    private readonly HwndSourceHook _hook;
    private readonly HashSet<Key> _heldModifiers = new();
    private bool _disposed;

    public RawKeyboardInput(HwndSource source)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _hook = OnMessage;
        _source.AddHook(_hook);

        var devices = new[]
        {
            new RawInputDevice
            {
                UsagePage = 0x01,
                Usage = 0x06, // keyboard
                Flags = RidevInputSink,
                Target = source.Handle,
            },
        };

        if (!RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RawInputDevice>()))
        {
            _source.RemoveHook(_hook);
            throw new Win32Exception(Marshal.GetLastWin32Error(), "RegisterRawInputDevices(keyboard) failed.");
        }

        IsRegistered = true;
    }

    /// <summary>True once the keyboard usage page is registered.</summary>
    public bool IsRegistered { get; }

    /// <summary>Raised for every physical key report (true = key down, false = key up).</summary>
    public event Action<Key, bool>? KeyChanged;

    /// <summary>Physical modifier state tracked from raw reports, independent of IME processing.</summary>
    public ModifierKeys Modifiers { get; private set; }

    /// <summary>Forgets all held keys (focus loss/release) so a stale modifier cannot leak.</summary>
    public void Reset()
    {
        _heldModifiers.Clear();
        Modifiers = ModifierKeys.None;
    }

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

            var header = Marshal.PtrToStructure<RawInputHeader>(buffer);
            if (header.Type != 1)
            {
                return; // RIM_TYPEKEYBOARD
            }

            var keyboard = Marshal.PtrToStructure<RawKeyboard>(
                IntPtr.Add(buffer, Marshal.SizeOf<RawInputHeader>()));
            ProcessKeyboard(keyboard);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private void ProcessKeyboard(RawKeyboard keyboard)
    {
        if (keyboard.Message is not (WmKeyDown or WmKeyUp or WmSysKeyDown or WmSysKeyUp))
        {
            return; // ignore WM_CHAR-style notifications if any driver sends them
        }

        var isDown = (keyboard.Flags & RiKeyBreak) == 0;
        var key = ResolveKey(keyboard);
        if (key is Key.None or Key.ImeProcessed or Key.DeadCharProcessed)
        {
            return;
        }

        UpdateModifiers(key, isDown);
        KeyChanged?.Invoke(key, isDown);
    }

    private void UpdateModifiers(Key key, bool isDown)
    {
        if (key is not (Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl or
                        Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin))
        {
            return;
        }

        if (isDown)
        {
            _heldModifiers.Add(key);
        }
        else
        {
            _heldModifiers.Remove(key);
        }

        var modifiers = ModifierKeys.None;
        if (_heldModifiers.Contains(Key.LeftShift) || _heldModifiers.Contains(Key.RightShift))
        {
            modifiers |= ModifierKeys.Shift;
        }

        if (_heldModifiers.Contains(Key.LeftCtrl) || _heldModifiers.Contains(Key.RightCtrl))
        {
            modifiers |= ModifierKeys.Control;
        }

        if (_heldModifiers.Contains(Key.LeftAlt) || _heldModifiers.Contains(Key.RightAlt))
        {
            modifiers |= ModifierKeys.Alt;
        }

        if (_heldModifiers.Contains(Key.LWin) || _heldModifiers.Contains(Key.RWin))
        {
            modifiers |= ModifierKeys.Windows;
        }

        Modifiers = modifiers;
    }

    private static Key ResolveKey(RawKeyboard keyboard)
    {
        var virtualKey = (int)keyboard.VKey;
        if (virtualKey is 0 or FakeKey)
        {
            // Fake keys (0xFF) are shift/ctrl/alt and some lock keys; the scan code carries the
            // physical side. MAPVK_VSC_TO_VK_EX (3) returns VK_LSHIFT/RSHIFT etc.
            virtualKey = MapScanCode(keyboard.MakeCode, keyboard.Flags);
        }

        if (virtualKey is 0 or VkProcessKey)
        {
            // A legacy IME can leave VK_PROCESSKEY on the raw report too; recover from the scan code.
            virtualKey = MapScanCode(keyboard.MakeCode, keyboard.Flags);
        }

        return virtualKey == 0 ? Key.None : KeyInterop.KeyFromVirtualKey(virtualKey);
    }

    private static int MapScanCode(ushort makeCode, ushort flags)
    {
        if (makeCode == 0)
        {
            return 0;
        }

        // For the extended variants (right Ctrl/Alt, navigation keys) MAPVK expects the E0 prefix
        // in the high byte of the scan code.
        var scan = (uint)makeCode;
        if ((flags & RiKeyE0) != 0)
        {
            scan |= 0xE000;
        }

        return (int)MapVirtualKey(scan, 3);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _source.RemoveHook(_hook);
        Reset();

        var devices = new[]
        {
            new RawInputDevice
            {
                UsagePage = 0x01,
                Usage = 0x06,
                Flags = RidevRemove,
                Target = IntPtr.Zero,
            },
        };

        RegisterRawInputDevices(devices, 1, (uint)Marshal.SizeOf<RawInputDevice>());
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

    [StructLayout(LayoutKind.Sequential)]
    private struct RawKeyboard
    {
        public ushort MakeCode;
        public ushort Flags;
        public ushort Reserved;
        public ushort VKey;
        public uint Message;
        public uint ExtraInformation;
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
    private static extern uint MapVirtualKey(uint code, uint mapType);
}
