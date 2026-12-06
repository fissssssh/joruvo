using System.Runtime.InteropServices;
using Joruvo.Core.Protocol;
using FFmpeg.AutoGen;

namespace Joruvo.Media;

/// <summary>
/// FFmpeg audio decoder for scrcpy streams (Opus / AAC / FLAC) plus libswresample conversion to
/// the sink format (48 kHz, stereo, interleaved s16).
/// </summary>
/// <remarks>
/// The scrcpy config packet is used as codec extradata. Opus packets carry a scrcpy-only
/// <c>AOPUSHDR</c> frame in front of the standard <c>OpusHead</c>; that prefix is stripped here.
/// Decode errors are reported through <see cref="DecodeErrors"/> and logged, never thrown per
/// packet: audio must not take the video session down.
/// </remarks>
public sealed unsafe class FfmpegAudioDecoder : IDisposable
{
    private const int AVErrorEagain = -11;
    private const int AVErrorEof = -541478725;
    private const int MaxLoggedErrors = 5;

    private readonly AudioCodec _codec;
    private readonly int _outputSampleRate;
    private readonly int _outputChannels;

    private AVCodecContext* _context;
    private AVPacket* _packet;
    private AVFrame* _frame;
    private SwrContext* _swr;
    private byte* _extradata;
    private byte[] _pcm = [];
    private bool _rawPcm;
    private bool _disposed;
    private int _loggedErrors;

    // Resampler input format, recreated when the decoder changes it mid-stream.
    private int _swrInputRate;
    private int _swrInputFormat = -1;
    private int _swrInputChannels;

    public FfmpegAudioDecoder(
        AudioCodec codec,
        int outputSampleRate = AudioStatistics.SampleRate,
        int outputChannels = AudioStatistics.Channels)
    {
        if (codec is AudioCodec.Unknown)
        {
            throw new ArgumentException("Unknown audio codec.", nameof(codec));
        }

        _codec = codec;
        _outputSampleRate = outputSampleRate;
        _outputChannels = outputChannels;
    }

    public bool IsOpen { get; private set; }

    public int OutputSampleRate => _outputSampleRate;

    public int OutputChannels => _outputChannels;

    /// <summary>Number of decoded FFmpeg frames (one AVFrame each).</summary>
    public long DecodedFrames { get; private set; }

    public long DecodeErrors { get; private set; }

    public string? LastError { get; private set; }

    public Action<string>? Log { get; set; }

    public static AVCodecID MapCodec(AudioCodec codec) => codec switch
    {
        AudioCodec.Opus => AVCodecID.AV_CODEC_ID_OPUS,
        AudioCodec.Aac => AVCodecID.AV_CODEC_ID_AAC,
        AudioCodec.Flac => AVCodecID.AV_CODEC_ID_FLAC,
        _ => throw new NotSupportedException($"Audio codec {codec} is not decoded by FFmpeg."),
    };

    /// <summary>
    /// Opens the decoder from a scrcpy audio config packet. May be called again when a new session
    /// starts. <paramref name="config"/> is empty when the server never sent one.
    /// </summary>
    public void Open(ReadOnlySpan<byte> config)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        CloseContext();

        if (_codec == AudioCodec.Raw)
        {
            // scrcpy's "raw" mode sends PCM s16le straight from AudioRecord; there is no extradata.
            _rawPcm = true;
            IsOpen = true;
            return;
        }

        FfmpegRuntime.Initialize();
        var codecId = MapCodec(_codec);
        var codec = ffmpeg.avcodec_find_decoder(codecId);
        if (codec is null)
        {
            throw new NotSupportedException($"FFmpeg has no decoder for {codecId}.");
        }

        if (_packet is null)
        {
            _packet = ffmpeg.av_packet_alloc();
            _frame = ffmpeg.av_frame_alloc();
            if (_packet is null || _frame is null)
            {
                throw new OutOfMemoryException("FFmpeg failed to allocate audio packet/frame.");
            }
        }

        var extradata = NormalizeExtradata(_codec, config);
        _context = CreateContext(codec, extradata);
        var result = ffmpeg.avcodec_open2(_context, codec, null);
        if (result < 0 && !extradata.IsEmpty)
        {
            Log?.Invoke(
                $"audio decoder: open with {extradata.Length}B extradata failed " +
                $"({DescribeError(result)}); retrying without extradata");
            CloseContext();
            _context = CreateContext(codec, ReadOnlySpan<byte>.Empty);
            result = ffmpeg.avcodec_open2(_context, codec, null);
        }

        if (result < 0)
        {
            var error = DescribeError(result);
            CloseContext();
            throw new InvalidOperationException($"avcodec_open2 failed for {codecId}: {error}");
        }

        IsOpen = true;
        Log?.Invoke(
            $"audio decoder: {CodecIds.Name(_codec)} → {_outputSampleRate} Hz/" +
            $"{_outputChannels}ch s16 ({(extradata.IsEmpty ? "no config" : extradata.Length + "B config")})");
    }

    /// <summary>
    /// Decodes one encoded packet and invokes <paramref name="onPcm"/> for every resampled buffer.
    /// The buffer is reused by the next call: copy it before returning.
    /// </summary>
    public void Decode(ReadOnlySpan<byte> data, long pts, Action<byte[], int> onPcm)
    {
        ArgumentNullException.ThrowIfNull(onPcm);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!IsOpen)
        {
            throw new InvalidOperationException("The audio decoder is not open.");
        }

        if (data.IsEmpty)
        {
            return;
        }

        if (_rawPcm)
        {
            EnsurePcmCapacity(data.Length);
            data.CopyTo(_pcm);
            onPcm(_pcm, data.Length);
            DecodedFrames++;
            return;
        }

        if (_context is null || _packet is null || _frame is null)
        {
            throw new InvalidOperationException("The audio decoder is not open.");
        }

        ffmpeg.av_packet_unref(_packet);
        var result = ffmpeg.av_new_packet(_packet, data.Length);
        if (result < 0)
        {
            throw new InvalidOperationException($"av_new_packet failed: {DescribeError(result)}");
        }

        data.CopyTo(new Span<byte>(_packet->data, data.Length));
        _packet->pts = pts;
        _packet->dts = pts;

        result = ffmpeg.avcodec_send_packet(_context, _packet);
        if (result == AVErrorEagain)
        {
            DrainFrames(onPcm);
            result = ffmpeg.avcodec_send_packet(_context, _packet);
        }

        if (result < 0 && result != AVErrorEof)
        {
            ReportError($"avcodec_send_packet: {DescribeError(result)}");
            return;
        }

        DrainFrames(onPcm);
    }

    private AVCodecContext* CreateContext(AVCodec* codec, ReadOnlySpan<byte> extradata)
    {
        var context = ffmpeg.avcodec_alloc_context3(codec);
        if (context is null)
        {
            throw new OutOfMemoryException("avcodec_alloc_context3 failed.");
        }

        context->pkt_timebase = new AVRational { num = 1, den = 1_000_000 };
        SetExtradata(context, extradata);
        return context;
    }

    private void DrainFrames(Action<byte[], int> onPcm)
    {
        while (true)
        {
            ffmpeg.av_frame_unref(_frame);
            var result = ffmpeg.avcodec_receive_frame(_context, _frame);
            if (result == AVErrorEagain || result == AVErrorEof)
            {
                return;
            }

            if (result < 0)
            {
                ReportError($"avcodec_receive_frame: {DescribeError(result)}");
                return;
            }

            DecodedFrames++;
            ConvertFrame(onPcm);
        }
    }

    private void ConvertFrame(Action<byte[], int> onPcm)
    {
        var inputFormat = _frame->format;
        var inputRate = _frame->sample_rate;
        var inputChannels = _frame->ch_layout.nb_channels;
        if (inputRate <= 0)
        {
            inputRate = _outputSampleRate;
        }

        if (inputChannels <= 0)
        {
            inputChannels = _outputChannels;
        }

        if (_swr is null ||
            _swrInputRate != inputRate ||
            _swrInputFormat != inputFormat ||
            _swrInputChannels != inputChannels)
        {
            ConfigureResampler(inputRate, inputFormat, inputChannels);
        }

        var outSamples = ffmpeg.swr_get_out_samples(_swr, _frame->nb_samples);
        if (outSamples <= 0)
        {
            outSamples = _frame->nb_samples;
        }

        // Leave a little headroom: resampling ratios (e.g. 44100 → 48000) round up.
        outSamples += 256;
        var bytesPerFrame = _outputChannels * sizeof(short);
        EnsurePcmCapacity(outSamples * bytesPerFrame);

        fixed (byte* pcm = _pcm)
        {
            var output = pcm;
            var converted = ffmpeg.swr_convert(_swr, &output, outSamples, _frame->extended_data, _frame->nb_samples);
            if (converted < 0)
            {
                ReportError($"swr_convert: {DescribeError(converted)}");
                return;
            }

            if (converted > 0)
            {
                onPcm(_pcm, converted * bytesPerFrame);
            }
        }
    }

    private void ConfigureResampler(int inputRate, int inputFormat, int inputChannels)
    {
        if (_swr is not null)
        {
            var previous = _swr;
            ffmpeg.swr_free(&previous);
            _swr = null;
        }

        AVChannelLayout inputLayout;
        ffmpeg.av_channel_layout_default(&inputLayout, inputChannels);
        AVChannelLayout outputLayout;
        ffmpeg.av_channel_layout_default(&outputLayout, _outputChannels);

        // Taking the address of a field is not allowed; allocate through a local pointer.
        var swr = _swr;
        var result = ffmpeg.swr_alloc_set_opts2(
            &swr,
            &outputLayout,
            AVSampleFormat.AV_SAMPLE_FMT_S16,
            _outputSampleRate,
            &inputLayout,
            (AVSampleFormat)inputFormat,
            inputRate,
            0,
            null);
        _swr = swr;
        if (result < 0 || _swr is null)
        {
            throw new InvalidOperationException($"swr_alloc_set_opts2 failed: {DescribeError(result)}");
        }

        result = ffmpeg.swr_init(_swr);
        if (result < 0)
        {
            throw new InvalidOperationException($"swr_init failed: {DescribeError(result)}");
        }

        _swrInputRate = inputRate;
        _swrInputFormat = inputFormat;
        _swrInputChannels = inputChannels;
    }

    private void EnsurePcmCapacity(int bytes)
    {
        if (_pcm.Length < bytes)
        {
            _pcm = new byte[Math.Max(bytes, 4096)];
        }
    }

    private void ReportError(string message)
    {
        DecodeErrors++;
        LastError = message;
        if (_loggedErrors < MaxLoggedErrors)
        {
            _loggedErrors++;
            Log?.Invoke("audio decode error: " + message);
        }
    }

    /// <summary>
    /// Turns the scrcpy config packet into the extradata FFmpeg expects. Opus carries
    /// <c>AOPUSHDR</c> + u64 length before the standard <c>OpusHead</c>.
    /// </summary>
    public static ReadOnlySpan<byte> NormalizeExtradata(AudioCodec codec, ReadOnlySpan<byte> config)
    {
        if (codec == AudioCodec.Opus &&
            config.Length >= 16 &&
            config[..8].SequenceEqual("AOPUSHDR"u8))
        {
            return config[16..];
        }

        return config;
    }

    private void SetExtradata(AVCodecContext* context, ReadOnlySpan<byte> extradata)
    {
        if (extradata.IsEmpty)
        {
            return;
        }

        var padding = ffmpeg.AV_INPUT_BUFFER_PADDING_SIZE;
        var buffer = (byte*)ffmpeg.av_malloc((nuint)(extradata.Length + padding));
        if (buffer is null)
        {
            throw new OutOfMemoryException("av_malloc failed for audio extradata.");
        }

        extradata.CopyTo(new Span<byte>(buffer, extradata.Length));
        new Span<byte>(buffer + extradata.Length, padding).Clear();
        context->extradata = buffer;
        context->extradata_size = extradata.Length;
        _extradata = buffer;
    }

    private void CloseContext()
    {
        IsOpen = false;
        _rawPcm = false;

        if (_swr is not null)
        {
            var swr = _swr;
            ffmpeg.swr_free(&swr);
            _swr = null;
        }

        _swrInputRate = 0;
        _swrInputFormat = -1;
        _swrInputChannels = 0;

        if (_context is not null)
        {
            // avcodec_free_context() also frees context->extradata.
            var context = _context;
            ffmpeg.avcodec_free_context(&context);
            _context = null;
            _extradata = null;
        }
        else if (_extradata is not null)
        {
            ffmpeg.av_free(_extradata);
            _extradata = null;
        }
    }

    private static string DescribeError(int code)
    {
        var buffer = stackalloc byte[512];
        ffmpeg.av_strerror(code, buffer, 512);
        var text = Marshal.PtrToStringAnsi((IntPtr)buffer) ?? "unknown error";
        return $"{text} ({code})";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CloseContext();

        if (_packet is not null)
        {
            var packet = _packet;
            ffmpeg.av_packet_free(&packet);
            _packet = null;
        }

        if (_frame is not null)
        {
            var frame = _frame;
            ffmpeg.av_frame_free(&frame);
            _frame = null;
        }
    }
}
