using System.Buffers.Binary;
using System.Text;
using Joruvo.Core.Protocol;

namespace Joruvo.Core.Tests;

public sealed class PacketHeaderTests
{
    [Fact]
    public void SessionPacket_ParsesSizeAndResizeFlag()
    {
        var header = MakeSessionHeader(1080, 1920, clientResized: true);

        var session = PacketHeader.ParseSession(header);

        Assert.Equal(1080, session.Width);
        Assert.Equal(1920, session.Height);
        Assert.True(session.ClientResized);
    }

    [Fact]
    public void MediaPacket_ParsesPtsAndFlags()
    {
        var header = MakeMediaHeader(pts: 1234567, size: 42, config: true, keyFrame: true);

        var media = PacketHeader.ParseMedia(header);

        Assert.Equal(1234567, media.Pts);
        Assert.Equal(42, media.Size);
        Assert.True(media.IsConfig);
        Assert.True(media.IsKeyFrame);
    }

    [Fact]
    public async Task VideoStreamReader_SkipsSessionAndReturnsMedia()
    {
        var stream = new MemoryStream();
        WriteUInt32(stream, 0x68323634); // "h264"
        stream.Write(MakeSessionHeader(1920, 1080, false));
        stream.Write(MakeMediaHeader(1000, 3, false, true));
        stream.Write([1, 2, 3]);
        stream.Position = 0;

        var reader = new VideoStreamReader(stream);
        Assert.Equal(VideoCodec.H264, await reader.ReadCodecAsync());

        var packet = await reader.ReadPacketAsync();
        Assert.NotNull(packet);
        Assert.Equal(1000, packet.Pts);
        Assert.True(packet.IsKeyFrame);
        Assert.False(packet.IsConfig);
        Assert.Equal(new byte[] { 1, 2, 3 }, packet.Data.ToArray());

        packet.Dispose();
    }

    [Fact]
    public async Task VideoStreamReader_RejectsDisabledStream()
    {
        var stream = new MemoryStream();
        WriteUInt32(stream, 0);
        stream.Position = 0;

        var reader = new VideoStreamReader(stream);
        var exception = await Assert.ThrowsAsync<ScrcpyStreamDisabledException>(() => reader.ReadCodecAsync());
        Assert.Equal(0, exception.Code);
    }

    [Fact]
    public async Task AudioStreamReader_ReadsOpusCodecAndPacket()
    {
        var stream = new MemoryStream();
        WriteUInt32(stream, 0x6F707573); // "opus"
        stream.Write(MakeMediaHeader(77, 4, true, false));
        stream.Write([9, 8, 7, 6]);
        stream.Position = 0;

        var reader = new AudioStreamReader(stream);
        Assert.Equal(AudioCodec.Opus, await reader.ReadCodecAsync());

        var packet = await reader.ReadPacketAsync();
        Assert.NotNull(packet);
        Assert.Equal(77, packet.Pts);
        Assert.True(packet.IsConfig);
        Assert.Equal(new byte[] { 9, 8, 7, 6 }, packet.Data.ToArray());
        packet.Dispose();
    }

    internal static byte[] MakeSessionHeader(int width, int height, bool clientResized)
    {
        var header = new byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(header, 0x8000_0000u | (clientResized ? 1u : 0u));
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), (uint)height);
        return header;
    }

    internal static byte[] MakeMediaHeader(long pts, int size, bool config, bool keyFrame)
    {
        var header = new byte[12];
        ulong flags = (ulong)pts;
        if (config)
        {
            flags |= 1UL << 62;
        }

        if (keyFrame)
        {
            flags |= 1UL << 61;
        }

        BinaryPrimitives.WriteUInt64BigEndian(header, flags);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), (uint)size);
        return header;
    }

    private static void WriteUInt32(Stream stream, uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
        stream.Write(buffer);
    }
}
