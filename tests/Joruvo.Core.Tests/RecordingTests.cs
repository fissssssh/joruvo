using System.Buffers.Binary;
using Joruvo.Core.Media;
using Joruvo.Core.Protocol;

namespace Joruvo.Core.Tests;

public sealed class RecordingTests
{
    [Fact]
    public void Header_RoundTrips()
    {
        using var stream = new MemoryStream();
        RecordingFile.WriteHeader(stream);

        Assert.Equal(RecordingFile.HeaderSize, stream.Length);
        stream.Position = 0;
        var header = RecordingFile.ReadHeader(stream);

        Assert.Equal(RecordingFile.CurrentVersion, header.Version);
        Assert.Equal(RecordingFile.HeaderSize, stream.Position);
    }

    [Fact]
    public void Header_RejectsForeignData()
    {
        using var stream = new MemoryStream("h264...."u8.ToArray());
        var exception = Assert.Throws<ScrcpyProtocolException>(() => RecordingFile.ReadHeader(stream));
        Assert.Contains("DSCR", exception.Message);
    }

    [Fact]
    public void Header_RejectsUnknownVersion()
    {
        using var stream = new MemoryStream();
        RecordingFile.WriteHeader(stream);
        stream.GetBuffer()[4] = 99;
        stream.Position = 0;

        Assert.Throws<ScrcpyProtocolException>(() => RecordingFile.ReadHeader(stream));
    }

    [Fact]
    public void RecordingStream_MirrorsEveryRead()
    {
        var payload = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        using var inner = new MemoryStream(payload);
        using var recording = new MemoryStream();
        using (var tee = new RecordingVideoStream(inner, recording, leaveInnerOpen: true, leaveRecordingOpen: true))
        {
            var buffer = new byte[3];
            Assert.Equal(3, tee.Read(buffer, 0, 3));
            Assert.Equal(payload[..3], buffer);
            Assert.Equal(3, tee.RecordedBytes);

            var span = new byte[2].AsSpan();
            Assert.Equal(2, tee.Read(span));
            Assert.Equal(5, tee.RecordedBytes);
        }

        Assert.Equal(payload[..5], recording.ToArray());
    }

    [Fact]
    public async Task RecordingSource_ParsesSessionConfigAndPackets()
    {
        var path = Path.Combine(Path.GetTempPath(), $"joruvo-{Guid.NewGuid():N}.joruvo");
        await File.WriteAllBytesAsync(path, BuildRecording());

        try
        {
            await using var source = await RecordingVideoSource.OpenAsync(path, paceRealtime: false);

            Assert.Equal(VideoCodec.H264, source.Codec);
            Assert.Null(source.Session);

            using var config = await source.ReadPacketAsync();
            Assert.NotNull(config);
            Assert.True(config!.IsConfig);
            Assert.Equal(new byte[] { 0xAA, 0xBB }, config.Data.ToArray());
            Assert.Equal(new VideoSession(640, 360, false), source.Session);

            using var media = await source.ReadPacketAsync();
            Assert.NotNull(media);
            Assert.False(media!.IsConfig);
            Assert.True(media.IsKeyFrame);
            Assert.Equal(12345, media.Pts);
            Assert.Equal(new byte[] { 9, 8, 7 }, media.Data.ToArray());

            Assert.Null(await source.ReadPacketAsync());
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static byte[] BuildRecording()
    {
        using var stream = new MemoryStream();
        RecordingFile.WriteHeader(stream);

        Span<byte> codec = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(codec, CodecIds.ToId(VideoCodec.H264));
        stream.Write(codec);

        Span<byte> session = stackalloc byte[12];
        BinaryPrimitives.WriteUInt32BigEndian(session, 0x8000_0000);
        BinaryPrimitives.WriteUInt32BigEndian(session[4..], 640);
        BinaryPrimitives.WriteUInt32BigEndian(session[8..], 360);
        stream.Write(session);

        WritePacket(stream, 0, isConfig: true, isKeyFrame: false, new byte[] { 0xAA, 0xBB });
        WritePacket(stream, 12345, isConfig: false, isKeyFrame: true, new byte[] { 9, 8, 7 });
        return stream.ToArray();
    }

    private static void WritePacket(Stream stream, long pts, bool isConfig, bool isKeyFrame, byte[] payload)
    {
        var flags = (ulong)pts;
        if (isConfig)
        {
            flags |= 1UL << 62;
        }

        if (isKeyFrame)
        {
            flags |= 1UL << 61;
        }

        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(header, flags);
        BinaryPrimitives.WriteUInt32BigEndian(header[8..], (uint)payload.Length);
        stream.Write(header);
        stream.Write(payload);
    }
}
