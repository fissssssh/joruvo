using System.Diagnostics;
using Joruvo.Core.Protocol;

namespace Joruvo.Core.Media;

/// <summary>Source of encoded scrcpy video packets (live session or recording).</summary>
public interface IVideoPacketSource
{
    VideoCodec Codec { get; }

    VideoSession? Session { get; }

    event Action<VideoSession>? SessionChanged;

    ValueTask<VideoPacket?> ReadPacketAsync(CancellationToken cancellationToken = default);
}

/// <summary>Live video stream coming from a <see cref="ScrcpySession"/>.</summary>
public sealed class StreamVideoSource : IVideoPacketSource
{
    private readonly VideoStreamReader _reader;

    public StreamVideoSource(VideoStreamReader reader)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _reader.SessionChanged += OnSessionChanged;
    }

    public VideoCodec Codec => _reader.Codec;

    public VideoSession? Session => _reader.Session;

    public event Action<VideoSession>? SessionChanged;

    public ValueTask<VideoPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
    {
        return _reader.ReadPacketAsync(cancellationToken);
    }

    private void OnSessionChanged(VideoSession session) => SessionChanged?.Invoke(session);
}

/// <summary>Replays a recorded raw scrcpy video stream from disk.</summary>
public sealed class RecordingVideoSource : IVideoPacketSource, IAsyncDisposable
{
    private readonly FileStream _file;
    private readonly VideoStreamReader _reader;
    private readonly bool _paceRealtime;
    private readonly Stopwatch _clock = new();
    private long? _firstPts;
    private long _lastPts;

    private RecordingVideoSource(FileStream file, VideoStreamReader reader, VideoCodec codec, bool paceRealtime)
    {
        _file = file;
        _reader = reader;
        Codec = codec;
        _paceRealtime = paceRealtime;
        _reader.SessionChanged += OnSessionChanged;
    }

    public VideoCodec Codec { get; }

    public VideoSession? Session => _reader.Session;

    public string Path => _file.Name;

    public event Action<VideoSession>? SessionChanged;

    public static async Task<RecordingVideoSource> OpenAsync(
        string path,
        bool paceRealtime = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var file = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 1 << 16,
            FileOptions.SequentialScan);

        try
        {
            RecordingFile.ReadHeader(file);
            var reader = new VideoStreamReader(file);
            var codec = await reader.ReadCodecAsync(cancellationToken).ConfigureAwait(false);
            return new RecordingVideoSource(file, reader, codec, paceRealtime);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    public async ValueTask<VideoPacket?> ReadPacketAsync(CancellationToken cancellationToken = default)
    {
        var packet = await _reader.ReadPacketAsync(cancellationToken).ConfigureAwait(false);
        if (packet is null)
        {
            return null;
        }

        if (_paceRealtime && !packet.IsConfig)
        {
            await PaceAsync(packet.Pts, cancellationToken).ConfigureAwait(false);
        }

        return packet;
    }

    private async ValueTask PaceAsync(long pts, CancellationToken cancellationToken)
    {
        // The recording may start at PTS 0 and may reset its clock after a rotation, so track
        // both the first PTS and backwards jumps instead of assuming a monotonic start.
        if (_firstPts is null || pts < _lastPts)
        {
            _firstPts = pts;
            _clock.Restart();
        }

        _lastPts = pts;
        var wallUs = _clock.Elapsed.TotalMilliseconds * 1000.0;
        var streamUs = pts - _firstPts.Value;
        var aheadUs = streamUs - wallUs;
        if (aheadUs > 1000)
        {
            var delayMs = (int)Math.Min(1000, aheadUs / 1000);
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private void OnSessionChanged(VideoSession session) => SessionChanged?.Invoke(session);

    public ValueTask DisposeAsync()
    {
        _reader.SessionChanged -= OnSessionChanged;
        _file.Dispose();
        return ValueTask.CompletedTask;
    }
}
