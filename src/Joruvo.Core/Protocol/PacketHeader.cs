using System.Buffers.Binary;

namespace Joruvo.Core.Protocol;

/// <summary>Video capture session metadata (sent on every encoder restart, e.g. rotation).</summary>
public readonly record struct VideoSession(int Width, int Height, bool ClientResized);

/// <summary>Parsed 12-byte media packet header.</summary>
public readonly record struct MediaPacketHeader(long Pts, int Size, bool IsConfig, bool IsKeyFrame);

/// <summary>Parses the 12-byte headers used by scrcpy video/audio streams.</summary>
public static class PacketHeader
{
    public const int Length = 12;

    private const ulong SessionFlag = 1UL << 63;
    private const ulong ConfigFlag = 1UL << 62;
    private const ulong KeyFrameFlag = 1UL << 61;
    private const ulong PtsMask = (1UL << 61) - 1;

    public static bool IsSession(ReadOnlySpan<byte> header)
    {
        EnsureLength(header);
        return (header[0] & 0x80) != 0;
    }

    public static VideoSession ParseSession(ReadOnlySpan<byte> header)
    {
        EnsureLength(header);
        var flags = BinaryPrimitives.ReadUInt32BigEndian(header);
        if ((flags & 0x8000_0000) == 0)
        {
            throw new ScrcpyProtocolException("Not a session packet.");
        }

        var width = (int)BinaryPrimitives.ReadUInt32BigEndian(header[4..]);
        var height = (int)BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384)
        {
            throw new ScrcpyProtocolException($"Invalid session size {width}x{height}.");
        }

        return new VideoSession(width, height, (flags & 1) != 0);
    }

    public static MediaPacketHeader ParseMedia(ReadOnlySpan<byte> header)
    {
        EnsureLength(header);
        var ptsFlags = BinaryPrimitives.ReadUInt64BigEndian(header);
        if ((ptsFlags & SessionFlag) != 0)
        {
            throw new ScrcpyProtocolException("Not a media packet.");
        }

        var size = (int)BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
        if (size <= 0 || size > ScrcpyProtocol.MaxPacketSize)
        {
            throw new ScrcpyProtocolException($"Invalid packet size {size}.");
        }

        return new MediaPacketHeader(
            (long)(ptsFlags & PtsMask),
            size,
            (ptsFlags & ConfigFlag) != 0,
            (ptsFlags & KeyFrameFlag) != 0);
    }

    private static void EnsureLength(ReadOnlySpan<byte> header)
    {
        if (header.Length < Length)
        {
            throw new ArgumentException($"Header must be at least {Length} bytes.", nameof(header));
        }
    }
}
