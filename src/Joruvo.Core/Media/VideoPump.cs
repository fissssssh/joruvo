using Joruvo.Core.Protocol;

namespace Joruvo.Core.Media;

/// <summary>
/// Drains the video stream without decoding it. Useful for M0 handshake/protocol tests and for
/// feeding the current frame size to the input layer.
/// </summary>
public sealed class VideoPump
{
    private readonly VideoStreamReader _reader;
    private long _packets;
    private long _bytes;
    private long _configs;
    private long _keyFrames;

    public VideoPump(VideoStreamReader reader)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
    }

    public VideoSession? Session => _reader.Session;

    public long Packets => Interlocked.Read(ref _packets);

    public long Bytes => Interlocked.Read(ref _bytes);

    public long Configs => Interlocked.Read(ref _configs);

    public long KeyFrames => Interlocked.Read(ref _keyFrames);

    public event Action<VideoSession>? SessionChanged
    {
        add => _reader.SessionChanged += value;
        remove => _reader.SessionChanged -= value;
    }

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
                    if (packet.IsConfig)
                    {
                        Interlocked.Increment(ref _configs);
                    }

                    if (packet.IsKeyFrame)
                    {
                        Interlocked.Increment(ref _keyFrames);
                    }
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
