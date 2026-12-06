using System.Diagnostics;
using FFmpeg.AutoGen;

namespace Joruvo.Media;

/// <summary>
/// Isolates the pointer-based frame handling so the async <see cref="VideoPlayer"/> loop can stay
/// in safe code. Decodes one access unit and converts every produced frame immediately.
/// </summary>
internal sealed unsafe class VideoFramePipeline
{
    private readonly IVideoPresenter _presenter;
    private readonly VideoStatistics _statistics;
    private readonly DecodedFrameHandler _handler;

    private long _renderTicks;

    public VideoFramePipeline(IVideoPresenter presenter, VideoStatistics statistics)
    {
        _presenter = presenter;
        _statistics = statistics;
        _handler = OnFrame;
    }

    public void Decode(FfmpegVideoDecoder decoder, ReadOnlySpan<byte> accessUnit, long pts)
    {
        var framesBefore = decoder.DecodedFrames;
        var renderBefore = _renderTicks;
        var start = Stopwatch.GetTimestamp();
        decoder.Decode(accessUnit, pts, _handler);
        var total = Stopwatch.GetTimestamp() - start;
        var rendered = _renderTicks - renderBefore;
        var frames = decoder.DecodedFrames - framesBefore;
        if (frames <= 0)
        {
            return;
        }

        // The presenter callback (GPU convert + present) runs inside the decode call. Subtract it
        // so "decode" stays comparable between the D3DImage and swap-chain paths, where the latter
        // intentionally blocks on vsync / frame latency.
        _statistics.OnDecode(Math.Max(0, total - rendered), frames);
        _statistics.OnRendered(rendered);
    }

    private void OnFrame(AVFrame* frame, bool isHardware)
    {
        _statistics.SetHardware(isHardware);
        _statistics.SetVideoSize(frame->width, frame->height);

        var start = Stopwatch.GetTimestamp();
        if (isHardware)
        {
            _presenter.Render(frame);
        }
        else
        {
            _presenter.RenderSoftware(frame);
        }

        _renderTicks += Stopwatch.GetTimestamp() - start;
    }
}
