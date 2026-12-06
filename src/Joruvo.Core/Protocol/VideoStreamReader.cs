using System.Buffers;

namespace Joruvo.Core.Protocol;

/// <summary>An encoded video packet owned by the caller until disposed (buffer is pooled).</summary>
public sealed class VideoPacket : IDisposable
{
    private byte[]? _buffer;

    internal VideoPacket(byte[] buffer, int length, long pts, bool isConfig, bool isKeyFrame)
    {
        _buffer = buffer;
        Length = length;
        Pts = pts;
        IsConfig = isConfig;
        IsKeyFrame = isKeyFrame;
    }

    public int Length { get; }

    /// <summary>Device presentation timestamp in microseconds.</summary>
    public long Pts { get; }

    public bool IsConfig { get; }

    public bool IsKeyFrame { get; }

    public ReadOnlyMemory<byte> Data =>
        _buffer is null ? ReadOnlyMemory<byte>.Empty : _buffer.AsMemory(0, Length);

    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is not null)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

/// <summary>Reads the raw scrcpy video stream.</summary>
public sealed class VideoStreamReader
{
    private readonly Stream _stream;
    private readonly byte[] _header = new byte[PacketHeader.Length];

    public VideoStreamReader(Stream stream)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
    }

    public VideoCodec Codec { get; private set; } = VideoCodec.Unknown;

    public VideoSession? Session { get; private set; }

    /// <summary>Raised whenever the server starts a new capture session (rotation, resize).</summary>
    public event Action<VideoSession>? SessionChanged;

    public async Task<VideoCodec> ReadCodecAsync(CancellationToken cancellationToken = default)
    {
        var buffer = new byte[4];
        if (!await StreamUtil.ReadExactOrEofAsync(_stream, buffer, cancellationToken).ConfigureAwait(false))
        {
            throw new EndOfStreamException("The video stream closed before the codec id.");
        }

        var id = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(buffer);
        if (id is 0 or 1)
        {
            throw new ScrcpyStreamDisabledException((int)id);
        }

        if (!CodecIds.TryParseVideo(id, out var codec))
        {
            throw new ScrcpyProtocolException($"Unknown video codec id 0x{id:x8}.");
        }

        Codec = codec;
        return codec;
    }

    /// <summary>
    /// Reads the next media packet. Session packets update <see cref="Session"/> and are not
    /// returned. Returns null on a clean end of stream.
    /// </summary>
    public async ValueTask<VideoPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            if (!await StreamUtil.ReadExactOrEofAsync(_stream, _header, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            if (PacketHeader.IsSession(_header))
            {
                var session = PacketHeader.ParseSession(_header);
                Session = session;
                SessionChanged?.Invoke(session);
                continue;
            }

            var header = PacketHeader.ParseMedia(_header);
            var buffer = ArrayPool<byte>.Shared.Rent(header.Size);
            try
            {
                await StreamUtil.ReadExactAsync(
                    _stream,
                    buffer.AsMemory(0, header.Size),
                    cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                ArrayPool<byte>.Shared.Return(buffer);
                throw;
            }

            return new VideoPacket(buffer, header.Size, header.Pts, header.IsConfig, header.IsKeyFrame);
        }
    }
}
