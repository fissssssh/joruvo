using System.Runtime.InteropServices;
using Joruvo.Core.Protocol;
using FFmpeg.AutoGen;

namespace Joruvo.Media;

/// <summary>
/// Receives every decoded frame while the decoder owns its <see cref="AVFrame"/>. The frame is
/// only valid for the duration of the callback: copy or convert it (e.g. via
/// <see cref="VideoProcessorConverter"/>) before returning.
/// </summary>
public unsafe delegate void DecodedFrameHandler(AVFrame* frame, bool isHardware);

/// <summary>
/// Thin FFmpeg video decoder wrapper: Annex-B access units in, <see cref="AVFrame"/> callbacks out.
/// Hardware (D3D11VA) and software decoding share the same code path; the frame format tells which
/// path the decoder picked.
/// </summary>
public sealed unsafe class FfmpegVideoDecoder : IDisposable
{
    private const int AVERROR_EAGAIN = -11;
    private const int AVERROR_EOF = -541478725;

    private static readonly AVCodecContext_get_format FormatSelector = SelectPixelFormat;

    private readonly VideoCodec _codec;
    private readonly VideoDecodeOptions _options;
    private readonly GraphicsDevice? _graphics;
    private readonly AVFrame* _frame;
    private readonly AVPacket* _packet;
    private readonly GCHandle _self;

    private AVCodecContext* _context;
    private AVBufferRef* _hardwareDevice;
    private byte* _extradata;
    private bool _disposed;
    private bool _hardwareRequested;

    public FfmpegVideoDecoder(VideoCodec codec, VideoDecodeOptions options, GraphicsDevice? graphics)
    {
        ArgumentNullException.ThrowIfNull(options);
        FfmpegRuntime.Initialize(options.FfmpegPath);

        _codec = codec;
        _options = options;
        _graphics = graphics;
        _self = GCHandle.Alloc(this);

        _frame = ffmpeg.av_frame_alloc();
        _packet = ffmpeg.av_packet_alloc();
        if (_frame is null || _packet is null)
        {
            throw new OutOfMemoryException("FFmpeg failed to allocate frame/packet.");
        }
    }

    /// <summary>True once the decoder produced at least one D3D11 hardware frame.</summary>
    public bool IsHardware { get; private set; }

    /// <summary>True when the decoder has been opened from a config packet.</summary>
    public bool IsOpen => _context is not null;

    public int Width { get; private set; }

    public int Height { get; private set; }

    public long DecodedFrames { get; private set; }

    public Action<string>? Log { get; set; }

    public static AVCodecID MapCodec(VideoCodec codec) => codec switch
    {
        VideoCodec.H264 => AVCodecID.AV_CODEC_ID_H264,
        VideoCodec.H265 => AVCodecID.AV_CODEC_ID_HEVC,
        VideoCodec.Av1 => AVCodecID.AV_CODEC_ID_AV1,
        VideoCodec.Vp8 => AVCodecID.AV_CODEC_ID_VP8,
        VideoCodec.Vp9 => AVCodecID.AV_CODEC_ID_VP9,
        _ => throw new NotSupportedException($"Unsupported video codec {codec}."),
    };

    /// <summary>
    /// Opens (or reopens) the decoder with the codec extradata taken from the scrcpy config packet.
    /// Safe to call again when the server restarts its encoder (rotation/resolution change).
    /// </summary>
    public void Open(ReadOnlySpan<byte> extradata)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        CloseContext();

        var codecId = MapCodec(_codec);
        var codec = ffmpeg.avcodec_find_decoder(codecId);
        if (codec is null)
        {
            throw new NotSupportedException($"FFmpeg has no decoder for {codecId}.");
        }

        _context = ffmpeg.avcodec_alloc_context3(codec);
        if (_context is null)
        {
            throw new OutOfMemoryException("avcodec_alloc_context3 failed.");
        }

        _context->opaque = (void*)GCHandle.ToIntPtr(_self);
        _context->pkt_timebase = new AVRational { num = 1, den = 1_000_000 };
        if (_options.LowLatency)
        {
            _context->flags |= ffmpeg.AV_CODEC_FLAG_LOW_DELAY;
            _context->flags2 |= ffmpeg.AV_CODEC_FLAG2_FAST;
        }

        _hardwareRequested = false;
        if (_options.PreferHardware && _graphics is not null)
        {
            _hardwareRequested = AttachHardwareDevice();
            if (_hardwareRequested)
            {
                Log?.Invoke($"decoder: D3D11VA on {_graphics.AdapterName}");
            }
            else
            {
                Log?.Invoke("decoder: D3D11VA unavailable, using software decoding");
            }
        }

        _context->thread_count = _hardwareRequested ? 1 : 0;
        SetExtradata(extradata);

        var result = ffmpeg.avcodec_open2(_context, codec, null);
        if (result < 0 && _hardwareRequested)
        {
            Log?.Invoke($"decoder: hardware open failed ({DescribeError(result)}); retrying in software");
            CloseContext();
            _context = ffmpeg.avcodec_alloc_context3(codec);
            if (_context is null)
            {
                throw new OutOfMemoryException("avcodec_alloc_context3 failed.");
            }

            _context->opaque = (void*)GCHandle.ToIntPtr(_self);
            _context->pkt_timebase = new AVRational { num = 1, den = 1_000_000 };
            if (_options.LowLatency)
            {
                _context->flags |= ffmpeg.AV_CODEC_FLAG_LOW_DELAY;
                _context->flags2 |= ffmpeg.AV_CODEC_FLAG2_FAST;
            }

            _context->thread_count = 0;
            SetExtradata(extradata);
            result = ffmpeg.avcodec_open2(_context, codec, null);
        }

        if (result < 0)
        {
            CloseContext();
            throw new InvalidOperationException($"avcodec_open2 failed: {DescribeError(result)}");
        }
    }

    /// <summary>Feeds one Annex-B access unit and drains all frames it produces.</summary>
    public void Decode(ReadOnlySpan<byte> accessUnit, long pts, DecodedFrameHandler onFrame)
    {
        ArgumentNullException.ThrowIfNull(onFrame);
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_context is null)
        {
            throw new InvalidOperationException("Decoder is not open; a config packet is required first.");
        }

        if (accessUnit.IsEmpty)
        {
            return;
        }

        ffmpeg.av_packet_unref(_packet);
        var result = ffmpeg.av_new_packet(_packet, accessUnit.Length);
        if (result < 0)
        {
            throw new InvalidOperationException($"av_new_packet failed: {DescribeError(result)}");
        }

        accessUnit.CopyTo(new Span<byte>(_packet->data, accessUnit.Length));
        _packet->pts = pts;
        _packet->dts = pts;

        result = ffmpeg.avcodec_send_packet(_context, _packet);
        if (result == AVERROR_EAGAIN)
        {
            DrainFrames(onFrame);
            result = ffmpeg.avcodec_send_packet(_context, _packet);
        }

        if (result < 0 && result != AVERROR_EOF)
        {
            throw new InvalidOperationException($"avcodec_send_packet failed: {DescribeError(result)}");
        }

        DrainFrames(onFrame);
    }

    /// <summary>Flushes buffered frames (e.g. before a decoder restart).</summary>
    public void Flush()
    {
        if (_context is not null)
        {
            ffmpeg.avcodec_flush_buffers(_context);
        }
    }

    private void DrainFrames(DecodedFrameHandler onFrame)
    {
        while (true)
        {
            ffmpeg.av_frame_unref(_frame);
            var result = ffmpeg.avcodec_receive_frame(_context, _frame);
            if (result == AVERROR_EAGAIN || result == AVERROR_EOF)
            {
                return;
            }

            if (result < 0)
            {
                throw new InvalidOperationException($"avcodec_receive_frame failed: {DescribeError(result)}");
            }

            var hardware = _frame->format == (int)AVPixelFormat.AV_PIX_FMT_D3D11;
            if (hardware)
            {
                IsHardware = true;
            }

            Width = _frame->width;
            Height = _frame->height;
            onFrame(_frame, hardware);
            DecodedFrames++;
        }
    }

    private bool AttachHardwareDevice()
    {
        var deviceRef = ffmpeg.av_hwdevice_ctx_alloc(AVHWDeviceType.AV_HWDEVICE_TYPE_D3D11VA);
        if (deviceRef is null)
        {
            return false;
        }

        var deviceContext = (AVHWDeviceContext*)deviceRef->data;
        var d3d11 = (AVD3D11VADeviceContext*)deviceContext->hwctx;

        // FFmpeg releases the device/context when the AVHWDeviceContext is freed. Take our own
        // references so the renderer's D3D11 objects outlive the decoder.
        Marshal.AddRef(_graphics!.Device.NativePointer);
        Marshal.AddRef(_graphics.Context.NativePointer);
        d3d11->device = (FFmpeg.AutoGen.ID3D11Device*)_graphics.Device.NativePointer;
        d3d11->device_context = (FFmpeg.AutoGen.ID3D11DeviceContext*)_graphics.Context.NativePointer;

        var result = ffmpeg.av_hwdevice_ctx_init(deviceRef);
        if (result < 0)
        {
            Log?.Invoke($"decoder: av_hwdevice_ctx_init failed: {DescribeError(result)}");
            ffmpeg.av_buffer_unref(&deviceRef);
            return false;
        }

        _context->hw_device_ctx = ffmpeg.av_buffer_ref(deviceRef);
        _hardwareDevice = deviceRef;
        _context->get_format = FormatSelector;
        return true;
    }

    private static AVPixelFormat SelectPixelFormat(AVCodecContext* context, AVPixelFormat* formats)
    {
        try
        {
            var handle = GCHandle.FromIntPtr((IntPtr)context->opaque);
            if (handle.Target is FfmpegVideoDecoder { _hardwareDevice: not null })
            {
                for (var format = formats; *format != AVPixelFormat.AV_PIX_FMT_NONE; format++)
                {
                    if (*format == AVPixelFormat.AV_PIX_FMT_D3D11)
                    {
                        return *format;
                    }
                }
            }
        }
        catch
        {
            // Fall through to the decoder's first choice.
        }

        return *formats;
    }

    private void SetExtradata(ReadOnlySpan<byte> extradata)
    {
        if (extradata.IsEmpty || _context is null)
        {
            return;
        }

        var padding = ffmpeg.AV_INPUT_BUFFER_PADDING_SIZE;
        var buffer = (byte*)ffmpeg.av_malloc((nuint)(extradata.Length + padding));
        if (buffer is null)
        {
            throw new OutOfMemoryException("av_malloc failed for extradata.");
        }

        extradata.CopyTo(new Span<byte>(buffer, extradata.Length));
        new Span<byte>(buffer + extradata.Length, padding).Clear();
        _context->extradata = buffer;
        _context->extradata_size = extradata.Length;
        _extradata = buffer;
    }

    private void CloseContext()
    {
        if (_context is not null)
        {
            // avcodec_free_context() also frees ctx->extradata (which points at _extradata),
            // so the buffer must not be freed again here.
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

        if (_hardwareDevice is not null)
        {
            var hardwareDevice = _hardwareDevice;
            ffmpeg.av_buffer_unref(&hardwareDevice);
            _hardwareDevice = null;
        }

        IsHardware = false;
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

        var frame = _frame;
        ffmpeg.av_frame_free(&frame);
        var packet = _packet;
        ffmpeg.av_packet_free(&packet);
        _self.Free();
    }
}
