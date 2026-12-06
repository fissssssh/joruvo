using System.Diagnostics;

namespace Joruvo.Media;

/// <summary>Thread-safe counters for the video pipeline.</summary>
public sealed class VideoStatistics
{
    private readonly long _startTimestamp = Stopwatch.GetTimestamp();

    private long _packets;
    private long _bytes;
    private long _decodedFrames;
    private long _presentedFrames;
    private long _decodeTicks;
    private long _maxDecodeTicks;
    private long _renderTicks;
    private long _maxRenderTicks;
    private int _width;
    private int _height;
    private int _hardware;

    public void OnPacket(int bytes)
    {
        Interlocked.Increment(ref _packets);
        Interlocked.Add(ref _bytes, bytes);
    }

    public void OnDecode(long elapsedTicks, long frames)
    {
        if (frames <= 0)
        {
            return;
        }

        Interlocked.Add(ref _decodedFrames, frames);
        Interlocked.Add(ref _decodeTicks, elapsedTicks);

        var current = Interlocked.Read(ref _maxDecodeTicks);
        while (elapsedTicks > current)
        {
            var previous = Interlocked.CompareExchange(ref _maxDecodeTicks, elapsedTicks, current);
            if (previous == current)
            {
                break;
            }

            current = previous;
        }
    }

    public void OnPresented() => Interlocked.Increment(ref _presentedFrames);

    /// <summary>
    /// Time spent inside the presenter callback (GPU conversion + presentation). Kept separate
    /// from decode time because the swap-chain presenter blocks on vsync/frame latency here.
    /// </summary>
    public void OnRendered(long elapsedTicks)
    {
        if (elapsedTicks <= 0)
        {
            return;
        }

        Interlocked.Add(ref _renderTicks, elapsedTicks);

        var current = Interlocked.Read(ref _maxRenderTicks);
        while (elapsedTicks > current)
        {
            var previous = Interlocked.CompareExchange(ref _maxRenderTicks, elapsedTicks, current);
            if (previous == current)
            {
                break;
            }

            current = previous;
        }
    }

    public void SetVideoSize(int width, int height)
    {
        Volatile.Write(ref _width, width);
        Volatile.Write(ref _height, height);
    }

    public void SetHardware(bool hardware) => Volatile.Write(ref _hardware, hardware ? 1 : 0);

    public VideoStatsSnapshot Snapshot()
    {
        var elapsed = Stopwatch.GetElapsedTime(_startTimestamp);
        var packets = Interlocked.Read(ref _packets);
        var bytes = Interlocked.Read(ref _bytes);
        var frames = Interlocked.Read(ref _decodedFrames);
        var decodeTicks = Interlocked.Read(ref _decodeTicks);
        var maxTicks = Interlocked.Read(ref _maxDecodeTicks);
        var renderTicks = Interlocked.Read(ref _renderTicks);
        var maxRenderTicks = Interlocked.Read(ref _maxRenderTicks);

        var averageMs = frames > 0
            ? decodeTicks * 1000.0 / Stopwatch.Frequency / frames
            : 0;
        var maxMs = maxTicks * 1000.0 / Stopwatch.Frequency;
        var averageRenderMs = frames > 0
            ? renderTicks * 1000.0 / Stopwatch.Frequency / frames
            : 0;
        var maxRenderMs = maxRenderTicks * 1000.0 / Stopwatch.Frequency;
        var bitrate = elapsed.TotalSeconds > 0
            ? bytes * 8.0 / elapsed.TotalSeconds / 1_000_000
            : 0;

        return new VideoStatsSnapshot(
            packets,
            bytes,
            frames,
            Interlocked.Read(ref _presentedFrames),
            Volatile.Read(ref _width),
            Volatile.Read(ref _height),
            Volatile.Read(ref _hardware) != 0,
            averageMs,
            maxMs,
            averageRenderMs,
            maxRenderMs,
            bitrate,
            elapsed);
    }
}

public readonly record struct VideoStatsSnapshot(
    long Packets,
    long Bytes,
    long DecodedFrames,
    long PresentedFrames,
    int Width,
    int Height,
    bool Hardware,
    double AverageDecodeMs,
    double MaxDecodeMs,
    double AverageRenderMs,
    double MaxRenderMs,
    double BitrateMbps,
    TimeSpan Elapsed);
