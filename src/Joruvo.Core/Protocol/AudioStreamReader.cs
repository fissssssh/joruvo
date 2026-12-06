using System.Buffers;

namespace Joruvo.Core.Protocol;

/// <summary>An encoded audio packet owned by the caller until disposed (buffer is pooled).</summary>
public sealed class AudioPacket : IDisposable
{
    private byte[]? _buffer;

    internal AudioPacket(byte[] buffer, int length, long pts, bool isConfig)
    {
        _buffer = buffer;
        Length = length;
        Pts = pts;
        IsConfig = isConfig;
    }

    public int Length { get; }

    public long Pts { get; }

    public bool IsConfig { get; }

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

/// <summary>Reads the raw scrcpy audio stream (Opus/AAC/FLAC/raw).</summary>
public sealed class AudioStreamReader
{
    private readonly Stream _stream;
    private readonly byte[] _header = new byte[PacketHeader.Length];

    public AudioStreamReader(Stream stream)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
    }

    public AudioCodec Codec { get; private set; } = AudioCodec.Unknown;

    public async Task<AudioCodec> ReadCodecAsync(CancellationToken cancellationToken = default)
    {
        var buffer = new byte[4];
        if (!await StreamUtil.ReadExactOrEofAsync(_stream, buffer, cancellationToken).ConfigureAwait(false))
        {
            throw new EndOfStreamException("The audio stream closed before the codec id.");
        }

        var id = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(buffer);
        if (id is 0 or 1)
        {
            throw new ScrcpyStreamDisabledException((int)id);
        }

        if (!CodecIds.TryParseAudio(id, out var codec))
        {
            throw new ScrcpyProtocolException($"Unknown audio codec id 0x{id:x8}.");
        }

        Codec = codec;
        return codec;
    }

    public async ValueTask<AudioPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
    {
        if (!await StreamUtil.ReadExactOrEofAsync(_stream, _header, cancellationToken).ConfigureAwait(false))
        {
            return null;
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

        return new AudioPacket(buffer, header.Size, header.Pts, header.IsConfig);
    }
}
