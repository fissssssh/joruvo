using FFmpeg.AutoGen;

namespace Joruvo.Media;

/// <summary>
/// Output end of the video pipeline. Implementations own the GPU presentation surface and are
/// called from the media thread for every decoded frame. Two implementations exist:
/// <see cref="D3DImageVideoPresenter"/> (window mode, WPF composition) and
/// <see cref="SwapChainVideoPresenter"/> (game/fullscreen mode, HwndHost + flip-model swap chain
/// with a Direct2D HUD).
/// </summary>
public unsafe interface IVideoPresenter : IDisposable
{
    /// <summary>D3D11 device shared with the decoder so hardware frames stay zero-copy.</summary>
    GraphicsDevice Graphics { get; }

    /// <summary>Last video surface size in pixels (0 before the first decoded frame).</summary>
    int VideoWidth { get; }

    int VideoHeight { get; }

    long PresentedFrames { get; }

    Action<string>? Log { get; set; }

    /// <summary>Raised on the media thread when presentation fails fatally.</summary>
    event Action<Exception>? Faulted;

    /// <summary>
    /// Raised after a frame was handed to the output. For <see cref="D3DImageVideoPresenter"/> this
    /// runs on the UI thread; for <see cref="SwapChainVideoPresenter"/> on the media thread.
    /// </summary>
    event Action? FramePresented;

    event Action<string>? SnapshotSaved;

    event Action<string, Exception>? SnapshotFailed;

    /// <summary>Converts and presents one decoded hardware frame (media thread).</summary>
    void Render(AVFrame* frame);

    /// <summary>Converts and presents one software-decoded frame (media thread).</summary>
    void RenderSoftware(AVFrame* frame);

    /// <summary>Requests a BMP snapshot of the next rendered frame.</summary>
    void RequestSnapshot(string path);

    /// <summary>Processes a pending snapshot when the stream ends before another frame arrives.</summary>
    void FlushSnapshotRequest();
}
