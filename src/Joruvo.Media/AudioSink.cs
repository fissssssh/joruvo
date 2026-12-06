using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Joruvo.Media;

/// <summary>
/// PCM output used by <see cref="AudioPlayer"/>. Kept behind an interface so the playback logic
/// (buffering, drift correction, statistics) can be tested without a sound card.
/// </summary>
public interface IAudioSink : IDisposable
{
    bool IsAvailable { get; }

    string? FailureReason { get; }

    string? Description { get; }

    int SampleRate { get; }

    int Channels { get; }

    /// <summary>PCM currently queued in the sink and not yet consumed by the audio device.</summary>
    TimeSpan BufferedDuration { get; }

    /// <summary>Raised when the output device fails (device removed, format rejected, …).</summary>
    event Action<Exception>? Faulted;

    void Start();

    void Write(byte[] buffer, int count);

    /// <summary>Drops the oldest <paramref name="bytes"/> of queued PCM (latency correction).</summary>
    void DiscardOldest(int bytes);
}

/// <summary>
/// WASAPI shared-mode output with a 100 ms buffer. Shared mode means the Windows mixer resamples
/// if needed, so the sink always accepts 48 kHz/stereo/s16 regardless of the endpoint format.
/// </summary>
public sealed class WasapiAudioSink : IAudioSink
{
    private const int LatencyMs = 50;
    private const int BufferCapacityMs = 500;

    private readonly BufferedWaveProvider _buffer;
    private readonly WasapiOut _output;
    private readonly byte[] _scratch = new byte[16 * 1024];
    private bool _disposed;
    private bool _started;

    public WasapiAudioSink(int sampleRate = AudioStatistics.SampleRate, int channels = AudioStatistics.Channels)
    {
        SampleRate = sampleRate;
        Channels = channels;
        var format = new WaveFormat(sampleRate, 16, channels);
        _buffer = new BufferedWaveProvider(format)
        {
            BufferDuration = TimeSpan.FromMilliseconds(BufferCapacityMs),
            DiscardOnBufferOverflow = true,
            // WasapiOut stops its playback thread when a provider returns 0 bytes; ReadFully makes
            // an underrun produce silence instead, so the output survives packet gaps.
            ReadFully = true,
        };

        _output = new WasapiOut(AudioClientShareMode.Shared, useEventSync: true, LatencyMs);
        try
        {
            _output.Init(_buffer);
        }
        catch
        {
            _output.Dispose();
            throw;
        }

        _output.PlaybackStopped += OnPlaybackStopped;
        Description = DescribeDefaultDevice();
        IsAvailable = true;
    }

    public bool IsAvailable { get; private set; }

    public string? FailureReason { get; private set; }

    public string? Description { get; }

    public int SampleRate { get; }

    public int Channels { get; }

    public TimeSpan BufferedDuration => _buffer.BufferedDuration;

    public event Action<Exception>? Faulted;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started)
        {
            return;
        }

        _output.Play();
        _started = true;
    }

    public void Write(byte[] buffer, int count)
    {
        if (_disposed || count <= 0)
        {
            return;
        }

        _buffer.AddSamples(buffer, 0, count);
    }

    public void DiscardOldest(int bytes)
    {
        if (_disposed || bytes <= 0)
        {
            return;
        }

        var remaining = bytes;
        while (remaining > 0)
        {
            var chunk = Math.Min(remaining, _scratch.Length);
            var read = _buffer.Read(_scratch, 0, chunk);
            if (read <= 0)
            {
                return;
            }

            remaining -= read;
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.Exception is not null)
        {
            ReportFault(e.Exception);
            return;
        }

        // A stop without an exception usually means the endpoint was removed or reconfigured.
        ReportFault(new IOException("The audio output device stopped."));
    }

    private void ReportFault(Exception exception)
    {
        IsAvailable = false;
        FailureReason = exception.Message;
        Faulted?.Invoke(exception);
    }

    private static string? DescribeDefaultDevice()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return device.FriendlyName;
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _output.PlaybackStopped -= OnPlaybackStopped;
        try
        {
            _output.Stop();
        }
        catch
        {
            // The device may already be gone.
        }

        _output.Dispose();
    }
}
