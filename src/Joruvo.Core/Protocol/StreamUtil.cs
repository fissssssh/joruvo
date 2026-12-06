namespace Joruvo.Core.Protocol;

internal static class StreamUtil
{
    /// <summary>
    /// Reads exactly <paramref name="buffer"/>.Length bytes. Returns false only when the stream
    /// ends before the first byte (clean close at a message boundary).
    /// </summary>
    public static async ValueTask<bool> ReadExactOrEofAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer[read..], cancellationToken).ConfigureAwait(false);
            if (count == 0)
            {
                if (read == 0)
                {
                    return false;
                }

                throw new EndOfStreamException("Unexpected end of stream in the middle of a message.");
            }

            read += count;
        }

        return true;
    }

    public static async ValueTask ReadExactAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        if (!await ReadExactOrEofAsync(stream, buffer, cancellationToken).ConfigureAwait(false))
        {
            throw new EndOfStreamException("Unexpected end of stream.");
        }
    }
}
