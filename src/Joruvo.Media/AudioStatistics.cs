using System.Diagnostics;

namespace Joruvo.Media;

/// <summary>
/// Thread-safe counters for the audio playback pipeline. The player decodes and resamples every
/// stream to the sink format (48 kHz / stereo / s16), so byte counts convert directly to playback
/// time via <see cref="BytesPerMillisecond"/>.
/// </summary>
public sealed class AudioStatistics
{
    public const int SampleRate = 48_000;
    public const int Channels = 2;
    public const int BytesPerSample = sizeof(short);
    public const int BytesPerSecond = SampleRate * Channels * BytesPerSample;
    public const int BytesPerMillisecond = BytesPerSecond / 1000;

    private readonly long _startTimestamp = Stopwatch.GetTimestamp();
    private readonly ArrivalClock _arrival = new();

    private long _packets;
    private long _bytes;
    private long _pcmBytes;
    private long _droppedBytes;
    private long _silenceBytes;
    private long _decodedFrames;
    private long _decodeErrors;
    private long _decodeTicks;
    private long _maxDecodeTicks;
    private long _bufferMs;
    private long _targetMs = 100;
    private int _outputAvailable;
    private string? _outputDescription;
    private string? _outputError;

    public ArrivalClock Arrival => _arrival;

    public void OnPacket(int bytes)
    {
        Interlocked.Increment(ref _packets);
        Interlocked.Add(ref _bytes, bytes);
    }

    public void OnPcm(int bytes) => Interlocked.Add(ref _pcmBytes, bytes);

    public void OnDropped(int bytes) => Interlocked.Add(ref _droppedBytes, bytes);

    public void OnSilence(int bytes) => Interlocked.Add(ref _silenceBytes, bytes);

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

    public void OnDecodeError() => Interlocked.Increment(ref _decodeErrors);

    public void SetBuffer(double bufferedMs, int targetMs)
    {
        Volatile.Write(ref _bufferMs, (long)Math.Round(bufferedMs));
        Volatile.Write(ref _targetMs, targetMs);
    }

    public void SetOutput(bool available, string? description, string? error)
    {
        Volatile.Write(ref _outputAvailable, available ? 1 : 0);
        Volatile.Write(ref _outputDescription, description);
        Volatile.Write(ref _outputError, error);
    }

    public AudioStatsSnapshot Snapshot()
    {
        var elapsed = Stopwatch.GetElapsedTime(_startTimestamp);
        var packets = Interlocked.Read(ref _packets);
        var bytes = Interlocked.Read(ref _bytes);
        var pcmBytes = Interlocked.Read(ref _pcmBytes);
        var frames = Interlocked.Read(ref _decodedFrames);
        var decodeTicks = Interlocked.Read(ref _decodeTicks);
        var maxTicks = Interlocked.Read(ref _maxDecodeTicks);
        var bitrate = elapsed.TotalSeconds > 0 ? bytes * 8.0 / elapsed.TotalSeconds / 1_000_000 : 0;
        var averageDecodeMs = frames > 0 ? decodeTicks * 1000.0 / Stopwatch.Frequency / frames : 0;

        return new AudioStatsSnapshot(
            Packets: packets,
            Bytes: bytes,
            PcmBytes: pcmBytes,
            BitrateMbps: bitrate,
            DecodedFrames: frames,
            DecodeErrors: Interlocked.Read(ref _decodeErrors),
            AverageDecodeMs: averageDecodeMs,
            MaxDecodeMs: maxTicks * 1000.0 / Stopwatch.Frequency,
            BufferMs: Volatile.Read(ref _bufferMs),
            TargetBufferMs: (int)Volatile.Read(ref _targetMs),
            DroppedMs: Interlocked.Read(ref _droppedBytes) / (double)BytesPerMillisecond,
            SilenceMs: Interlocked.Read(ref _silenceBytes) / (double)BytesPerMillisecond,
            OutputAvailable: Volatile.Read(ref _outputAvailable) != 0,
            OutputDescription: Volatile.Read(ref _outputDescription),
            OutputError: Volatile.Read(ref _outputError),
            ArrivalOffsetMs: _arrival.OffsetMs,
            Elapsed: elapsed);
    }
}

public readonly record struct AudioStatsSnapshot(
    long Packets,
    long Bytes,
    long PcmBytes,
    double BitrateMbps,
    long DecodedFrames,
    long DecodeErrors,
    double AverageDecodeMs,
    double MaxDecodeMs,
    long BufferMs,
    int TargetBufferMs,
    double DroppedMs,
    double SilenceMs,
    bool OutputAvailable,
    string? OutputDescription,
    string? OutputError,
    double ArrivalOffsetMs,
    TimeSpan Elapsed);
