using Joruvo.Core.Media;
using Joruvo.Core.Protocol;

namespace Joruvo.Media;

/// <summary>
/// Drives a packet source through the FFmpeg decoder into the configured presenter.
/// One instance owns one video stream; <see cref="Start"/> may only be called once.
/// </summary>
public sealed class VideoPlayer : IAsyncDisposable
{
    private readonly IVideoPresenter _presenter;
    private readonly VideoDecodeOptions _options;
    private readonly VideoStatistics _statistics = new();
    private readonly ArrivalClock _arrival = new();
    private readonly VideoFramePipeline _pipeline;
    private readonly Action<Exception> _presenterFaultHandler;
    private readonly Action _presenterFrameHandler;

    private IVideoPacketSource? _source;
    private FfmpegVideoDecoder? _decoder;
    private CancellationTokenSource? _cts;
    private Task? _task;
    private volatile bool _stopRequested;
    private bool _disposed;

    public VideoPlayer(IVideoPresenter presenter, VideoDecodeOptions? options = null)
    {
        _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
        _options = options ?? new VideoDecodeOptions();
        _pipeline = new VideoFramePipeline(_presenter, _statistics);
        _presenterFaultHandler = exception => Faulted?.Invoke(exception);
        _presenterFrameHandler = _statistics.OnPresented;
        _presenter.Faulted += _presenterFaultHandler;
        _presenter.FramePresented += _presenterFrameHandler;
    }

    public VideoStatistics Statistics => _statistics;

    public VideoCodec Codec { get; private set; } = VideoCodec.Unknown;

    /// <summary>Estimated <c>arrival - pts</c> transport offset of the video stream.</summary>
    public double ArrivalOffsetMs => _arrival.OffsetMs;

    /// <summary>Raised on the decode thread when the server reports a new capture size.</summary>
    public event Action<VideoSession>? VideoSizeChanged;

    /// <summary>Raised on the decode thread when the stream ends without a fault (server exited).</summary>
    public event Action? Ended;

    public event Action<Exception>? Faulted;

    public event Action<string>? Log;

    public void Start(IVideoPacketSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_task is not null)
        {
            throw new InvalidOperationException("The player has already been started.");
        }

        _source = source;
        Codec = source.Codec;
        _source.SessionChanged += OnSessionChanged;
        _cts = new CancellationTokenSource();
        _task = Task.Run(() => RunAsync(source, _cts.Token));
    }

    /// <summary>
    /// Stops reading without waiting. Called before the owning socket is closed so the resulting
    /// I/O errors are treated as a normal shutdown (not as a decode fault worth reconnecting).
    /// </summary>
    public void RequestStop()
    {
        _stopRequested = true;
        _cts?.Cancel();
    }

    private async Task RunAsync(IVideoPacketSource source, CancellationToken cancellationToken)
    {
        try
        {
            Log?.Invoke($"video: {CodecIds.Name(source.Codec)}");
            while (!cancellationToken.IsCancellationRequested)
            {
                var packet = await source.ReadPacketAsync(cancellationToken).ConfigureAwait(false);
                if (packet is null)
                {
                    Log?.Invoke("video stream ended");
                    Ended?.Invoke();
                    break;
                }

                try
                {
                    _statistics.OnPacket(packet.Length);
                    if (packet.IsConfig)
                    {
                        OpenDecoder(source.Codec, packet.Data.Span);
                        continue;
                    }

                    if (packet.Pts > 0)
                    {
                        _arrival.Observe(packet.Pts);
                    }

                    EnsureDecoder(source.Codec);
                    _pipeline.Decode(_decoder!, packet.Data.Span, packet.Pts);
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
        catch (Exception ex)
        {
            // A disposal-induced socket error is not a fault worth reporting to the reconnect loop.
            if (!_disposed && !_stopRequested)
            {
                Log?.Invoke("video fault: " + ex.Message);
                Faulted?.Invoke(ex);
            }
        }
        finally
        {
            // The stream may have ended before a requested snapshot could be rendered.
            _presenter.FlushSnapshotRequest();
        }
    }

    private void EnsureDecoder(VideoCodec codec)
    {
        if (_decoder is not null)
        {
            return;
        }

        OpenDecoder(codec, ReadOnlySpan<byte>.Empty);
    }

    private void OpenDecoder(VideoCodec codec, ReadOnlySpan<byte> extradata)
    {
        _decoder?.Dispose();
        _decoder = new FfmpegVideoDecoder(
            codec,
            _options,
            _options.PreferHardware ? _presenter.Graphics : null)
        {
            Log = Log,
        };

        _decoder.Open(extradata);
        Log?.Invoke(_decoder.IsOpen
            ? $"decoder opened ({(extradata.IsEmpty ? "no config" : "config " + extradata.Length + "B")})"
            : "decoder failed to open");
    }

    private void OnSessionChanged(VideoSession session)
    {
        _statistics.SetVideoSize(session.Width, session.Height);
        VideoSizeChanged?.Invoke(session);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_source is not null)
        {
            _source.SessionChanged -= OnSessionChanged;
        }

        _presenter.Faulted -= _presenterFaultHandler;
        _presenter.FramePresented -= _presenterFrameHandler;

        _cts?.Cancel();
        if (_task is not null)
        {
            try
            {
                await _task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // Best effort shutdown.
            }

            _task = null;
        }

        _decoder?.Dispose();
        _decoder = null;
        _cts?.Dispose();
        _cts = null;
    }
}
