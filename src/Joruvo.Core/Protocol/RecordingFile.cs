namespace Joruvo.Core.Protocol;

/// <summary>Header of a <c>.joruvo</c> recording (raw scrcpy video stream dump).</summary>
public readonly record struct RecordingHeader(byte Version);

/// <summary>
/// Minimal container used to record the raw scrcpy video stream for offline replay.
/// The header is followed by the bytes of the video socket starting at the codec id, i.e. the
/// exact same byte stream a live session consumes.
/// </summary>
public static class RecordingFile
{
    public const int HeaderSize = 8;
    public const byte CurrentVersion = 1;

    private static ReadOnlySpan<byte> Magic => "DSCR"u8;

    public static void WriteHeader(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Span<byte> header = stackalloc byte[HeaderSize];
        Magic.CopyTo(header);
        header[4] = CurrentVersion;
        header[5] = 0;
        header[6] = 0;
        header[7] = 0;
        stream.Write(header);
    }

    public static RecordingHeader ReadHeader(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        Span<byte> header = stackalloc byte[HeaderSize];
        ReadExactly(stream, header);
        if (!header[..4].SequenceEqual(Magic))
        {
            throw new ScrcpyProtocolException(
                "Not a Joruvo recording (missing \"DSCR\" magic). Recordings are raw scrcpy video streams.");
        }

        var version = header[4];
        if (version == 0 || version > CurrentVersion)
        {
            throw new ScrcpyProtocolException($"Unsupported recording version {version}.");
        }

        return new RecordingHeader(version);
    }

    private static void ReadExactly(Stream stream, Span<byte> buffer)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var count = stream.Read(buffer[read..]);
            if (count == 0)
            {
                throw new EndOfStreamException("Unexpected end of recording header.");
            }

            read += count;
        }
    }
}
