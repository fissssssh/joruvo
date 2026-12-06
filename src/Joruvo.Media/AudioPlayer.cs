using System.Diagnostics;
using System.Runtime.InteropServices;
using Joruvo.Core.Protocol;

namespace Joruvo.Media;

/// <summary>Local audio playback options; all of them can be changed while playing.</summary>
public sealed record AudioPlayerOptions
{
    /// <summary>Target amount of decoded-but-not-yet-played PCM. 100 ms is a good USB/Wi-Fi default.</summary>
    public int BufferTargetMs { get; init; } = 100;

    /// <summary>0–100, applied on top of the buffered PCM.</summary>
    public int VolumePercent { get; init; } = 100;

    public bool Muted { get; init; }

    public AudioPlayerOptions Clamped() => this with
    {
        BufferTargetMs = Math.Clamp(BufferTargetMs, 40, 500),
        VolumePercent = Math.Clamp(VolumePercent, 0, 100),
    };
}

/// <summary>
/// Decodes the forwarded scrcpy audio stream and plays it through WASAPI.
/// </summary>
/// <remarks>
/// Audio runs on its own clock (no strict A/V sync in this milestone): the player keeps roughly
/// <see cref="AudioPlayerOptions.BufferTargetMs"/> of PCM queued, drops the oldest audio when the
/// queue grows past the high watermark (network burst) and inserts silence when it drains below the
/// low watermark (network stall). Decode/output failures never terminate the video session.
/// </remarks>
public sealed class AudioPlayer : IAsyncDisposable
{
    private const int ToleranceMs = 40;
    private static readonly TimeSpan SinkRetryInterval = TimeSpan.FromSeconds(5);

    private readonly AudioStreamReader _reader;
    private readonly Func<int, int, IAudioSink> _sinkFactory;
    private readonly AudioStatistics _statistics = new();
    private readonly byte[] _silence = new byte[8192];
    private readonly object _sinkGate = new();

    private CancellationTokenSource? _cts;
    private Task? _task;
    private FfmpegAudioDecoder? _decoder;
    private IAudioSink? _sink;
    private Exception? _sinkFault;
    private long _lastSinkAttempt;
    private bool _playing;
    private volatile bool _stopRequested;
    private bool _disposed;
    private int _decoderFailures;
    private int _bufferLogs;
    private int _bufferTargetMs = 100;
    private int _volumePercent = 100;
    private volatile bool _muted;

    public AudioPlayer(
        AudioStreamReader reader,
        AudioPlayerOptions? options = null,
        Func<int, int, IAudioSink>? sinkFactory = null)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        var clamped = (options ?? new AudioPlayerOptions()).Clamped();
        _bufferTargetMs = clamped.BufferTargetMs;
        _volumePercent = clamped.VolumePercent;
        _muted = clamped.Muted;
        _sinkFactory = sinkFactory ?? ((rate, channels) => new WasapiAudioSink(rate, channels));
    }

    public AudioCodec Codec => _reader.Codec;

    public AudioStatistics Statistics => _statistics;

    public bool IsOutputAvailable => Volatile.Read(ref _sink) is { IsAvailable: true };

    public string? OutputError { get; private set; }

    public int BufferTargetMs => Volatile.Read(ref _bufferTargetMs);

    public int VolumePercent => Volatile.Read(ref _volumePercent);

    public bool Muted => _muted;

    public event Action<string>? Log;

    /// <summary>Audio problems are reported here (and logged) but are never fatal to the session.</summary>
    public event Action<Exception>? Faulted;

    /// <summary>Starts the decode/playback loop. May only be called once.</summary>
    public void Start(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_task is not null)
        {
            throw new InvalidOperationException("The audio player has already been started.");
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _task = Task.Run(() => RunAsync(_cts.Token), CancellationToken.None);
    }

    public void ApplyPlaybackSettings(int bufferTargetMs, int volumePercent, bool muted)
    {
        Volatile.Write(ref _bufferTargetMs, Math.Clamp(bufferTargetMs, 40, 500));
        Volatile.Write(ref _volumePercent, Math.Clamp(volumePercent, 0, 100));
        _muted = muted;
    }

    /// <summary>Stops reading before the owning socket is closed (normal restart/shutdown).</summary>
    public void RequestStop()
    {
        _stopRequested = true;
        _cts?.Cancel();
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            Log?.Invoke($"audio: {Codec.ToString().ToLowerInvariant()} stream");
            while (!cancellationToken.IsCancellationRequested)
            {
                var packet = await _reader.ReadPacketAsync(cancellationToken).ConfigureAwait(false);
                if (packet is null)
                {
                    Log?.Invoke("audio stream ended");
                    break;
                }

                try
                {
                    _statistics.OnPacket(packet.Length);
                    if (packet.IsConfig)
                    {
                        OpenDecoder(packet.Data.Span);
                        continue;
                    }

                    if (packet.Pts > 0)
                    {
                        _statistics.Arrival.Observe(packet.Pts);
                    }

                    if (_decoder is null && !OpenDecoder(ReadOnlySpan<byte>.Empty))
                    {
                        continue;
                    }

                    if (_decoder is null)
                    {
                        continue;
                    }

                    Decode(packet.Data.Span, packet.Pts);
                }
                finally
                {
                    packet.Dispose();
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown (window closed or session restart).
            _stopRequested = true;
        }
        catch (Exception ex)
        {
            if (!_stopRequested)
            {
                Log?.Invoke("audio fault: " + ex.Message);
                Faulted?.Invoke(ex);
            }
        }
        finally
        {
            DetachSink();
            _decoder?.Dispose();
            _decoder = null;
        }
    }

    private void Decode(ReadOnlySpan<byte> data, long pts)
    {
        var framesBefore = _decoder!.DecodedFrames;
        var start = Stopwatch.GetTimestamp();
        try
        {
            _decoder.Decode(data, pts, OnPcm);
        }
        catch (Exception ex)
        {
            _statistics.OnDecodeError();
            Log?.Invoke("audio decode failed: " + ex.Message);
        }
        finally
        {
            _statistics.OnDecode(Stopwatch.GetTimestamp() - start, _decoder.DecodedFrames - framesBefore);
        }
    }

    private bool OpenDecoder(ReadOnlySpan<byte> config)
    {
        if (_decoder is { IsOpen: true })
        {
            if (!config.IsEmpty)
            {
                // A config packet after the decoder was opened without one: reopen with extradata.
                _decoder.Dispose();
                _decoder = null;
            }
            else
            {
                return true;
            }
        }

        if (_decoderFailures >= 2)
        {
            return false;
        }

        _decoder?.Dispose();
        _decoder = null;
        try
        {
            var decoder = new FfmpegAudioDecoder(Codec)
            {
                Log = line => Log?.Invoke(line),
            };
            decoder.Open(config);
            _decoder = decoder;
            return true;
        }
        catch (Exception ex)
        {
            _decoderFailures++;
            Log?.Invoke($"audio decoder unavailable: {ex.Message}");
            return false;
        }
    }

    private void OnPcm(byte[] buffer, int count)
    {
        // PCM is 16-bit interleaved; an odd byte can only come from a truncated packet.
        count &= ~1;
        if (count <= 0)
        {
            return;
        }

        _statistics.OnPcm(count);

        if (Volatile.Read(ref _sinkFault) is not null)
        {
            DetachSink();
        }

        if (!TryAttachSink())
        {
            _statistics.OnDropped(count);
            return;
        }

        var sink = Volatile.Read(ref _sink);
        if (sink is null || !sink.IsAvailable || _sinkFault is not null)
        {
            DetachSink();
            _statistics.OnDropped(count);
            return;
        }

        ApplyVolume(buffer, count);

        try
        {
            var target = Volatile.Read(ref _bufferTargetMs);
            sink.Write(buffer, count);
            var afterMs = sink.BufferedDuration.TotalMilliseconds;

            if (!_playing)
            {
                if (afterMs >= target)
                {
                    // Trim the overshoot caused by codecs whose frames are longer than the target
                    // (FLAC can emit ~85 ms frames), then start exactly at the requested latency.
                    if (afterMs > target + 10)
                    {
                        var trimBytes = MillisecondsToBytes(afterMs - target);
                        sink.DiscardOldest(trimBytes);
                        _statistics.OnDropped(trimBytes);
                        afterMs = sink.BufferedDuration.TotalMilliseconds;
                        if (_bufferLogs++ < 3)
                        {
                            Log?.Invoke($"audio buffer prefilled {afterMs + trimBytes / (double)AudioStatistics.BytesPerMillisecond:0} ms, trimmed to {afterMs:0} ms");
                        }
                    }

                    sink.Start();
                    _playing = true;
                    if (_bufferLogs++ < 3)
                    {
                        Log?.Invoke($"audio playback started at {afterMs:0}/{target} ms");
                    }
                }
            }
            else if (afterMs > target + ToleranceMs)
            {
                // Network/codec burst: drop the oldest PCM so latency returns to the target.
                var dropBytes = MillisecondsToBytes(afterMs - target);
                sink.DiscardOldest(dropBytes);
                _statistics.OnDropped(dropBytes);
                if (_bufferLogs++ < 3)
                {
                    Log?.Invoke($"audio buffer {afterMs:0} ms > {target} ms, dropped {dropBytes / (double)AudioStatistics.BytesPerMillisecond:0} ms");
                }
            }
            else if (afterMs < target - ToleranceMs)
            {
                // The stream stalled: top the queue back up with silence instead of stuttering.
                var fillBytes = MillisecondsToBytes(target - afterMs);
                WriteSilence(sink, fillBytes);
                _statistics.OnSilence(fillBytes);
                if (_bufferLogs++ < 3)
                {
                    Log?.Invoke($"audio buffer {afterMs:0} ms < {target} ms, inserted {fillBytes / (double)AudioStatistics.BytesPerMillisecond:0} ms silence");
                }
            }

            _statistics.SetBuffer(sink.BufferedDuration.TotalMilliseconds, target);
        }
        catch (Exception ex)
        {
            HandleSinkFault(ex);
            _statistics.OnDropped(count);
        }
    }

    private void ApplyVolume(byte[] buffer, int count)
    {
        var muted = _muted;
        var volume = Volatile.Read(ref _volumePercent) / 100f;
        if (muted || volume <= 0)
        {
            Array.Clear(buffer, 0, count);
            return;
        }

        if (volume >= 0.999f)
        {
            return;
        }

        var samples = MemoryMarshal.Cast<byte, short>(buffer.AsSpan(0, count));
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (short)Math.Clamp((int)(samples[i] * volume), short.MinValue, short.MaxValue);
        }
    }

    private void WriteSilence(IAudioSink sink, int bytes)
    {
        var remaining = bytes;
        while (remaining > 0)
        {
            var chunk = Math.Min(remaining, _silence.Length);
            sink.Write(_silence, chunk);
            remaining -= chunk;
        }
    }

    private bool TryAttachSink()
    {
        lock (_sinkGate)
        {
            if (_sink is { IsAvailable: true })
            {
                return true;
            }

            if (_sink is not null)
            {
                DropSinkLocked(Volatile.Read(ref _sinkFault)?.Message ?? "音频输出已停止");
            }

            var now = Stopwatch.GetTimestamp();
            if (_lastSinkAttempt != 0 &&
                Stopwatch.GetElapsedTime(_lastSinkAttempt) < SinkRetryInterval)
            {
                return false;
            }

            _lastSinkAttempt = now;
            try
            {
                var sink = _sinkFactory(AudioStatistics.SampleRate, AudioStatistics.Channels);
                sink.Faulted += OnSinkFaulted;
                Volatile.Write(ref _sink, sink);
                _playing = false;
                _sinkFault = null;
                OutputError = null;
                _statistics.SetOutput(true, sink.Description, null);
                Log?.Invoke("audio output: " + (sink.Description ?? "WASAPI default device"));
                return sink.IsAvailable;
            }
            catch (Exception ex)
            {
                OutputError = ex.Message;
                _statistics.SetOutput(false, null, ex.Message);
                Log?.Invoke("audio output unavailable: " + ex.Message);
                return false;
            }
        }
    }

    private void OnSinkFaulted(Exception exception)
    {
        // Called from the audio device thread: only record the fault, the decode loop cleans up.
        Volatile.Write(ref _sinkFault, exception);
    }    private void DetachSink()
    {
        lock (_sinkGate)
        {
            if (_sink is not null)
            {
                DropSinkLocked(Volatile.Read(ref _sinkFault)?.Message ?? "音频输出已停止");
            }
        }
    }

    private void DropSinkLocked(string error)
    {
        var sink = Volatile.Read(ref _sink);
        if (sink is null)
        {
            return;
        }

        sink.Faulted -= OnSinkFaulted;
        Volatile.Write(ref _sink, (IAudioSink?)null);
        _playing = false;
        OutputError = error;
        _statistics.SetOutput(false, null, error);
        if (!_disposed && !_stopRequested)
        {
            Log?.Invoke("audio output stopped: " + error);
        }
        try
        {
            sink.Dispose();
        }
        catch
        {
            // Best effort.
        }
    }

    private void HandleSinkFault(Exception exception)
    {
        Volatile.Write(ref _sinkFault, exception);
        DetachSink();
    }

    private static int MillisecondsToBytes(double milliseconds)
    {
        var bytes = (int)(milliseconds * AudioStatistics.BytesPerMillisecond);
        return Math.Max(0, bytes & ~1);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _stopRequested = true;
        _cts?.Cancel();
        if (_task is not null)
        {
            try
            {
                await _task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // Best effort.
            }

            _task = null;
        }

        DetachSink();
        _decoder?.Dispose();
        _decoder = null;
        _cts?.Dispose();
        _cts = null;
    }
}
