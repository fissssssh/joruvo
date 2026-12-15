namespace Joruvo.Core.Protocol;

/// <summary>Constants shared by the scrcpy client/server protocol (v5.0.1).</summary>
public static class ScrcpyProtocol
{
    /// <summary>Exact server version. The server rejects any mismatch.</summary>
    public const string ServerVersion = "5.0.1";

    /// <summary>Where the server jar is pushed on the device.</summary>
    public const string DeviceServerPath = "/data/local/tmp/scrcpy-server.jar";

    /// <summary>First candidate TCP port for the adb tunnel.</summary>
    public const int DefaultPort = 27183;

    /// <summary>Upper bound (inclusive) when scanning for a free tunnel port.</summary>
    public const int MaxPort = 27299;

    /// <summary>Device metadata is a fixed 64-byte UTF-8 buffer.</summary>
    public const int DeviceNameFieldLength = 64;

    /// <summary>Sanity limit for a single encoded video/audio packet.</summary>
    public const int MaxPacketSize = 32 * 1024 * 1024;

    /// <summary>Control message hard limit (256 KiB).</summary>
    public const int MaxControlMessageSize = 1 << 18;

    /// <summary>INJECT_TEXT maximum payload size in bytes.</summary>
    public const int MaxTextLength = 300;

    /// <summary>Maximum UTF-8 payload of a SET_CLIPBOARD message (256 KiB minus its header).</summary>
    public const int MaxClipboardTextLength = MaxControlMessageSize - 14;

    /// <summary>Maximum UTF-8 length of a UHID device name; the wire field is one byte, capped at 127.</summary>
    public const int UhidMaxNameLength = 127;

    /// <summary>Linux UHID_DATA_MAX: maximum size of a UHID report descriptor.</summary>
    public const int UhidMaxDescriptorSize = 4096;

    /// <summary>Linux UHID_DATA_MAX: maximum size of one UHID input report.</summary>
    public const int UhidMaxReportSize = 4096;

    /// <summary>Sequence value that asks the server to skip the clipboard acknowledgement.</summary>
    public const ulong SequenceInvalid = 0;

    /// <summary>Special pointer ids understood by the server.</summary>
    public const long PointerIdMouse = -1;
    public const long PointerIdGenericFinger = -2;
    public const long PointerIdVirtualFinger = -3;

    /// <summary>Socket name used by the server for a given scid.</summary>
    public static string SocketName(int scid) => $"scrcpy_{scid:x8}";
}
