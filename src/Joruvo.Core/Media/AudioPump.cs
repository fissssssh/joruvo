using Joruvo.Core.Protocol;

namespace Joruvo.Core.Media;

/// <summary>Drains the audio stream without decoding it (M0/protocol diagnostics).</summary>
public sealed class AudioPump
{
    private readonly AudioStreamReader _reader;
    private long _packets;
    private long _bytes;

    public AudioPump(AudioStreamReader reader)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
    }

    public long Packets => Interlocked.Read(ref _packets);

    public long Bytes => Interlocked.Read(ref _bytes);

    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var packet = await _reader.ReadPacketAsync(cancellationToken).ConfigureAwait(false);
                if (packet is null)
                {
                    break;
                }

                try
                {
                    Interlocked.Increment(ref _packets);
                    Interlocked.Add(ref _bytes, packet.Length);
                }
                finally
                {
                    packet.Dispose();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown.
        }
    }
}
