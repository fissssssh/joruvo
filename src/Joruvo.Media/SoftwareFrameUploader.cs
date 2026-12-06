using FFmpeg.AutoGen;

namespace Joruvo.Media;

/// <summary>
/// Converts software-decoded frames (YUV420P/NV12/...) to BGRA with sws_scale and uploads them into
/// the presenter's BGRA texture. Both presenters share this path so a software-decoded session looks
/// identical in window mode and game/fullscreen mode.
/// </summary>
internal sealed unsafe class SoftwareFrameUploader : IDisposable
{
    private SwsContext* _sws;
    private int _width;
    private int _height;
    private int _format;
    private byte[]? _buffer;

    public void Upload(VideoProcessorConverter converter, AVFrame* frame)
    {
        var width = frame->width;
        var height = frame->height;
        var format = frame->format;
        if (_sws is null || _width != width || _height != height || _format != format)
        {
            if (_sws is not null)
            {
                ffmpeg.sws_freeContext(_sws);
                _sws = null;
            }

            _sws = ffmpeg.sws_getContext(
                width,
                height,
                (AVPixelFormat)format,
                width,
                height,
                AVPixelFormat.AV_PIX_FMT_BGRA,
                (int)SwsFlags.SWS_BILINEAR,
                null,
                null,
                null);
            if (_sws is null)
            {
                throw new NotSupportedException($"sws_getContext failed for pixel format {(AVPixelFormat)format}.");
            }

            _width = width;
            _height = height;
            _format = format;
            _buffer = new byte[width * height * 4];
        }

        var buffer = _buffer ??= new byte[width * height * 4];
        fixed (byte* destination = buffer)
        {
            var destinationData = new byte*[4] { destination, null, null, null };
            var destinationStride = new int[4] { width * 4, 0, 0, 0 };
            var sourceData = new byte*[4] { frame->data[0], frame->data[1], frame->data[2], frame->data[3] };
            var sourceStride = new int[4] { frame->linesize[0], frame->linesize[1], frame->linesize[2], frame->linesize[3] };
            ffmpeg.sws_scale(_sws, sourceData, sourceStride, 0, height, destinationData, destinationStride);
        }

        converter.UploadBgra(buffer, width * 4);
    }

    public void Dispose()
    {
        if (_sws is not null)
        {
            ffmpeg.sws_freeContext(_sws);
            _sws = null;
        }
    }
}
