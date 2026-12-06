using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Joruvo.Core.Media;
using FFmpeg.AutoGen;
using SharpGen.Runtime;
using Vortice;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using DrawingRectangleF = System.Drawing.RectangleF;
using ID2D1Image = Vortice.Direct2D1.ID2D1Image;
using ID3D11Texture2D = Vortice.Direct3D11.ID3D11Texture2D;
using IDXGISurface = Vortice.DXGI.IDXGISurface;
using D2DAlphaMode = Vortice.DCommon.AlphaMode;
using DxgiAlphaMode = Vortice.DXGI.AlphaMode;

namespace Joruvo.Media;

/// <summary>
/// Game/fullscreen presenter: a flip-model DXGI swap chain bound to the child HWND created by the
/// WPF <c>HwndHost</c>, with <c>MaximumFrameLatency = 1</c> and the frame-latency waitable object.
/// Unlike <see cref="D3DImageVideoPresenter"/> it is not tied to WPF's composition pass, so it avoids
/// the extra copy and the compositor tick. The HUD is drawn into the same back buffer with
/// Direct2D/DirectWrite because WPF content cannot be placed above an HWND (airspace).
///
/// All GPU work happens on the media thread; the UI thread only publishes the child window handle,
/// the target size, visibility and the latest <see cref="HudSnapshot"/>.
/// </summary>
public sealed unsafe class SwapChainVideoPresenter : IVideoPresenter
{
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 0x102;
    private const int DxgiStatusOccluded = unchecked((int)0x087A0001);
    private const int DxgiErrorInvalidCall = unchecked((int)0x887A0001);
    private const int D2DErrRecreateTarget = unchecked((int)0x8899000C);

    private readonly object _gpuLock = new();
    private readonly SoftwareFrameUploader _softwareUploader = new();
    private readonly bool _requestTearing;

    private VideoProcessorConverter? _converter;
    private int _videoWidth;
    private int _videoHeight;

    private IntPtr _hwnd;
    private int _targetWidth;
    private int _targetHeight;
    private int _visible;
    private int _disposed;
    private int _faulted;
    private string? _pendingSnapshot;
    private HudSnapshot _hud = HudSnapshot.Hidden;
    private long _presentedFrames;
    private int _waitTimeouts;
    private long _lastStateLogTicks;
    private long _lastPresentTicks;
    private int _hudDirty;
    private int _hudRefreshBusy;
    private readonly Timer _hudRefreshTimer;

    private ID2D1Device? _d2dDevice;
    private ID2D1DeviceContext? _deviceContext;
    private SwapChainHud? _hudRenderer;
    private ID2D1Bitmap1? _targetBitmap;
    private ID2D1Bitmap1? _videoBitmap;
    private IDXGISwapChain1? _swapChain;
    private IDXGISwapChain2? _swapChain2;
    private IntPtr _waitable;
    private IntPtr _swapChainHwnd;
    private int _swapWidth;
    private int _swapHeight;
    private bool _occluded;
    private volatile bool _tearing;
    private int _syncInterval = 1;

    public SwapChainVideoPresenter(bool vsync = true)
    {
        _requestTearing = !vsync;
        Graphics = GraphicsDevice.Create();
        _hudRefreshTimer = new Timer(OnHudRefreshTimer, null, 400, 400);
    }

    public GraphicsDevice Graphics { get; }

    public int VideoWidth => Volatile.Read(ref _videoWidth);

    public int VideoHeight => Volatile.Read(ref _videoHeight);

    public long PresentedFrames => Interlocked.Read(ref _presentedFrames);

    /// <summary>True when the swap chain presents with tearing (vsync disabled and supported).</summary>
    public bool Tearing => _tearing;

    public string DescribeRenderer => _tearing ? "swapchain (tearing)" : "swapchain (vsync)";

    public Action<string>? Log { get; set; }

    public event Action<Exception>? Faulted;

    public event Action? FramePresented;

    public event Action<string>? SnapshotSaved;

    public event Action<string, Exception>? SnapshotFailed;

    /// <summary>Child HWND created by the WPF HwndHost; pass <see cref="IntPtr.Zero"/> to detach.</summary>
    public void AttachWindow(IntPtr hwnd) => Interlocked.Exchange(ref _hwnd, hwnd);

    /// <summary>Client area of the video host in physical pixels (UI thread).</summary>
    public void SetTargetSize(int width, int height)
    {
        Interlocked.Exchange(ref _targetWidth, width);
        Interlocked.Exchange(ref _targetHeight, height);
    }

    /// <summary>Hides the surface while a WPF overlay (loading/help/log/error) needs the window.</summary>
    public void SetVisible(bool visible)
    {
        Volatile.Write(ref _visible, visible ? 1 : 0);
        if (visible)
        {
            Interlocked.Exchange(ref _hudDirty, 1);
        }
    }

    /// <summary>Latest HUD content; the media thread picks it up on the next frame.</summary>
    public void UpdateHud(HudSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Volatile.Write(ref _hud, snapshot);
        Interlocked.Exchange(ref _hudDirty, 1);
    }

    /// <summary>Converts one decoded hardware frame and presents it (media thread).</summary>
    public void Render(AVFrame* frame)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Convert(frame, hardware: true);
        PresentFrame();
    }

    /// <summary>Converts one software-decoded frame and presents it (media thread).</summary>
    public void RenderSoftware(AVFrame* frame)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        Convert(frame, hardware: false);
        PresentFrame();
    }

    private void Convert(AVFrame* frame, bool hardware)
    {
        EnsureConverter(frame->width, frame->height);

        lock (_gpuLock)
        {
            if (Volatile.Read(ref _disposed) != 0 || _converter is null)
            {
                return;
            }

            if (hardware)
            {
                _converter.Render(frame);
            }
            else
            {
                _softwareUploader.Upload(_converter, frame);
            }

            ProcessSnapshotLocked();
        }
    }

    private void EnsureConverter(int width, int height)
    {
        lock (_gpuLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (_converter is { } current && current.Width == width && current.Height == height)
            {
                return;
            }

            var previous = _converter;
            _videoBitmap?.Dispose();
            _videoBitmap = null;
            _converter = new VideoProcessorConverter(Graphics, width, height);
            Volatile.Write(ref _videoWidth, width);
            Volatile.Write(ref _videoHeight, height);
            previous?.Dispose();
        }

        Log?.Invoke($"video surface: {width}x{height} (swapchain)");
    }

    private void PresentFrame(bool countPresent = true)
    {
        if (Volatile.Read(ref _disposed) != 0 || Volatile.Read(ref _faulted) != 0)
        {
            return;
        }

        if (!countPresent)
        {
            // The HUD refresh timer only needs to redraw a static screen; skip when video frames
            // are already flowing so it never steals a slot from the decode thread.
            var last = Interlocked.Read(ref _lastPresentTicks);
            if (last != 0 && Stopwatch.GetElapsedTime(last) < TimeSpan.FromMilliseconds(250))
            {
                return;
            }
        }

        var hwnd = Interlocked.CompareExchange(ref _hwnd, IntPtr.Zero, IntPtr.Zero);
        var width = Volatile.Read(ref _targetWidth);
        var height = Volatile.Read(ref _targetHeight);
        if (hwnd == IntPtr.Zero || width <= 0 || height <= 0 || Volatile.Read(ref _visible) == 0)
        {
            LogPendingState(hwnd, width, height);
            return;
        }

        var presented = false;
        lock (_gpuLock)
        {
            if (Volatile.Read(ref _disposed) != 0 || _converter is null)
            {
                return;
            }

            try
            {
                if (!countPresent && _swapChain is null)
                {
                    // Only the decode thread creates the swap chain; the HUD refresh timer merely
                    // repaints an existing one.
                    return;
                }

                EnsureDirect2D();
                EnsureSwapChain(hwnd, width, height);
                if (_occluded && !EndOcclusion())
                {
                    return;
                }

                if (!WaitForFrameLatency())
                {
                    return;
                }

                EnsureVideoBitmap();
                if (!DrawFrame(width, height))
                {
                    return;
                }

                var flags = _tearing ? PresentFlags.AllowTearing : PresentFlags.None;
                var result = _swapChain!.Present((uint)_syncInterval, flags);
                if (result.Code == DxgiStatusOccluded)
                {
                    _occluded = true;
                    return;
                }

                if (result.Code == DxgiErrorInvalidCall)
                {
                    // Lost the window/back buffer association (e.g. resize race): rebuild next frame.
                    ReleaseSwapChain();
                    return;
                }

                if (result.Failure)
                {
                    result.CheckError();
                }

                _occluded = false;
                presented = true;
                Interlocked.Exchange(ref _lastPresentTicks, Stopwatch.GetTimestamp());
            }
            catch (Exception ex)
            {
                SafeReleaseSwapChain();
                ReportFault(ex);
            }
        }

        if (presented && countPresent)
        {
            Interlocked.Increment(ref _presentedFrames);
            FramePresented?.Invoke();
        }
    }

    /// <summary>
    /// Repaints the last frame with fresh HUD content when the device is not sending frames
    /// (static screen). Without this the HUD would freeze until the screen changes, and toasts or
    /// the H key would appear to do nothing.
    /// </summary>
    private void OnHudRefreshTimer(object? state)
    {
        if (Volatile.Read(ref _disposed) != 0 ||
            Volatile.Read(ref _faulted) != 0 ||
            Volatile.Read(ref _visible) == 0 ||
            Interlocked.Exchange(ref _hudDirty, 0) == 0)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _hudRefreshBusy, 1, 0) != 0)
        {
            return;
        }

        try
        {
            PresentFrame(countPresent: false);
        }
        catch (Exception ex)
        {
            ReportFault(ex);
        }
        finally
        {
            Interlocked.Exchange(ref _hudRefreshBusy, 0);
        }
    }

    /// <summary>Draws video + HUD into the back buffer. Returns false when the target was lost.</summary>
    private bool DrawFrame(int width, int height)
    {
        var context = _deviceContext!;
        var converter = _converter!;
        var viewport = VideoViewport.FitInside(converter.Width, converter.Height, width, height);

        var hud = Volatile.Read(ref _hud);
        EnsureHudRenderer(hud);

        context.BeginDraw();
        context.Clear(new Color4(0f, 0f, 0f, 1f));
        context.DrawBitmap(
            _videoBitmap!,
            new DrawingRectangleF(
                (float)viewport.Left,
                (float)viewport.Top,
                (float)viewport.Width,
                (float)viewport.Height),
            1f,
            InterpolationMode.Linear,
            new DrawingRectangleF(0, 0, converter.Width, converter.Height),
            null);

        _hudRenderer?.Update(hud);
        _hudRenderer?.Draw(context, width, height, new DrawingRectangleF(
            (float)viewport.Left,
            (float)viewport.Top,
            (float)viewport.Width,
            (float)viewport.Height));

        var end = context.EndDraw();
        if (!end.Failure)
        {
            return true;
        }

        if (end.Code == D2DErrRecreateTarget)
        {
            Log?.Invoke("swapchain: Direct2D target lost, recreating it");
            ReleaseSwapChain();
            return false;
        }

        end.CheckError();
        return false;
    }

    private void EnsureHudRenderer(HudSnapshot hud)
    {
        var scale = (float)Math.Clamp(hud.DpiScale, 0.75, 4.0);
        if (_hudRenderer is not null && Math.Abs(_hudRenderer.Scale - scale) < 0.01f)
        {
            return;
        }

        _hudRenderer?.Dispose();
        _hudRenderer = new SwapChainHud(_deviceContext!, scale);
        _hudRenderer.Update(hud);
    }

    private void EnsureDirect2D()
    {
        if (_deviceContext is not null)
        {
            return;
        }

        using var dxgiDevice = Graphics.Device.QueryInterface<IDXGIDevice>();
        _d2dDevice = D2D1.D2D1CreateDevice(dxgiDevice, null);
        _deviceContext = _d2dDevice.CreateDeviceContext(DeviceContextOptions.None);
        _hudRenderer = new SwapChainHud(_deviceContext, 1f);
    }

    private void EnsureVideoBitmap()
    {
        if (_videoBitmap is not null)
        {
            return;
        }

        using var surface = _converter!.OutputTexture.QueryInterface<IDXGISurface>();
        var properties = new BitmapProperties1(new PixelFormat(Format.B8G8R8A8_UNorm, D2DAlphaMode.Ignore), 96f, 96f);
        _videoBitmap = _deviceContext!.CreateBitmapFromDxgiSurface(surface, properties);
    }

    private void EnsureSwapChain(IntPtr hwnd, int width, int height)
    {
        if (_swapChain is null || _swapChainHwnd != hwnd)
        {
            ReleaseSwapChain();
            CreateSwapChain(hwnd, width, height);
            return;
        }

        if (_swapWidth != width || _swapHeight != height)
        {
            ResizeSwapChain(width, height);
        }
    }

    private void CreateSwapChain(IntPtr hwnd, int width, int height)
    {
        using var dxgiDevice = Graphics.Device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        using var factory2 = adapter.GetParent<IDXGIFactory2>();
        using var factory = adapter.GetParent<IDXGIFactory>();

        factory.MakeWindowAssociation(hwnd, WindowAssociationFlags.IgnoreAll);

        _tearing = false;
        if (_requestTearing)
        {
            using var factory5 = factory2.QueryInterfaceOrNull<IDXGIFactory5>();
            _tearing = factory5 is not null && factory5.PresentAllowTearing;
            if (!_tearing)
            {
                Log?.Invoke("swapchain: tearing is not supported by this system, using vsync");
            }
        }

        _syncInterval = _tearing ? 0 : 1;
        var flags = SwapChainFlags.FrameLatencyWaitableObject |
                    (_tearing ? SwapChainFlags.AllowTearing : SwapChainFlags.None);

        var description = new SwapChainDescription1
        {
            Width = (uint)width,
            Height = (uint)height,
            Format = Format.B8G8R8A8_UNorm,
            Stereo = false,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 2,
            Scaling = Scaling.Stretch,
            SwapEffect = SwapEffect.FlipDiscard,
            AlphaMode = DxgiAlphaMode.Ignore,
            Flags = flags,
        };

        _swapChain = factory2.CreateSwapChainForHwnd(Graphics.Device, hwnd, description, null, null);
        _swapChain2 = _swapChain.QueryInterface<IDXGISwapChain2>();
        _swapChain2.MaximumFrameLatency = 1;
        _waitable = _swapChain2.FrameLatencyWaitableObject;
        _swapChainHwnd = hwnd;
        _swapWidth = width;
        _swapHeight = height;
        _occluded = false;
        CreateTargetBitmap();

        Log?.Invoke(
            $"swapchain: {width}x{height}, 2 buffers, {(_tearing ? "tearing (no vsync)" : "vsync")}, " +
            "MaximumFrameLatency=1");
    }

    private void CreateTargetBitmap()
    {
        using var buffer = _swapChain!.GetBuffer<ID3D11Texture2D>(0);
        using var surface = buffer.QueryInterface<IDXGISurface>();
        var properties = new BitmapProperties1(
            new PixelFormat(Format.B8G8R8A8_UNorm, D2DAlphaMode.Ignore),
            96f,
            96f,
            BitmapOptions.Target | BitmapOptions.CannotDraw);
        _targetBitmap = _deviceContext!.CreateBitmapFromDxgiSurface(surface, properties);
        _deviceContext.Target = (ID2D1Image)_targetBitmap;
    }

    private void ResizeSwapChain(int width, int height)
    {
        _deviceContext!.Target = null;
        _targetBitmap?.Dispose();
        _targetBitmap = null;

        var flags = SwapChainFlags.FrameLatencyWaitableObject |
                    (_tearing ? SwapChainFlags.AllowTearing : SwapChainFlags.None);
        var result = _swapChain!.ResizeBuffers(0, (uint)width, (uint)height, Format.Unknown, flags);
        if (result.Code == DxgiErrorInvalidCall)
        {
            ReleaseSwapChain();
            return;
        }

        result.CheckError();
        _swapWidth = width;
        _swapHeight = height;
        CreateTargetBitmap();
        Log?.Invoke($"swapchain: resized to {width}x{height}");
    }

    private bool WaitForFrameLatency()
    {
        if (_waitable == IntPtr.Zero)
        {
            return true;
        }

        var wait = WaitForSingleObject(_waitable, 200);
        if (wait == WaitObject0)
        {
            return true;
        }

        if (wait == WaitTimeout)
        {
            if (Interlocked.Increment(ref _waitTimeouts) % 120 == 1)
            {
                Log?.Invoke("swapchain: frame-latency wait timed out; dropped a frame");
            }

            return false;
        }

        return false;
    }

    private bool EndOcclusion()
    {
        var result = _swapChain!.Present(0, PresentFlags.Test);
        if (result.Code == DxgiStatusOccluded)
        {
            return false;
        }

        if (result.Failure)
        {
            result.CheckError();
        }

        _occluded = false;
        return true;
    }

    private void ReleaseSwapChain()
    {
        try
        {
            if (_deviceContext is not null)
            {
                _deviceContext.Target = null;
            }
        }
        catch
        {
            // Best effort during teardown.
        }

        _targetBitmap?.Dispose();
        _targetBitmap = null;
        _swapChain2?.Dispose();
        _swapChain2 = null;
        _waitable = IntPtr.Zero;
        _swapChain?.Dispose();
        _swapChain = null;
        _swapChainHwnd = IntPtr.Zero;
        _swapWidth = 0;
        _swapHeight = 0;
        _occluded = false;
    }

    private void SafeReleaseSwapChain()
    {
        try
        {
            ReleaseSwapChain();
        }
        catch
        {
            // Never mask the original error.
        }
    }

    private void ReportFault(Exception exception)
    {
        if (Interlocked.Exchange(ref _faulted, 1) != 0)
        {
            return;
        }

        Log?.Invoke("swapchain fault: " + exception.Message);
        Faulted?.Invoke(exception);
    }

    /// <summary>Explains (at most once per 2 s) why a frame cannot be presented yet.</summary>
    private void LogPendingState(IntPtr hwnd, int width, int height)
    {
        var now = Environment.TickCount64;
        if (now - _lastStateLogTicks < 2000)
        {
            return;
        }

        _lastStateLogTicks = now;
        Log?.Invoke(
            $"swapchain pending: hwnd=0x{hwnd.ToInt64():X} target={width}x{height} " +
            $"visible={(Volatile.Read(ref _visible) != 0 ? "yes" : "no")}");
    }

    private void ProcessSnapshotLocked()
    {
        var path = Interlocked.Exchange(ref _pendingSnapshot, null);
        if (path is null || _converter is null)
        {
            return;
        }

        try
        {
            _converter.SaveBmp(path);
            SnapshotSaved?.Invoke(path);
        }
        catch (Exception ex)
        {
            SnapshotFailed?.Invoke(path, ex);
        }
    }

    public void RequestSnapshot(string path)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Interlocked.Exchange(ref _pendingSnapshot, path);
    }

    public void FlushSnapshotRequest()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_gpuLock)
        {
            ProcessSnapshotLocked();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _hudRefreshTimer.Dispose();

        lock (_gpuLock)
        {
            _softwareUploader.Dispose();
            _hudRenderer?.Dispose();
            _hudRenderer = null;
            ReleaseSwapChain();
            _videoBitmap?.Dispose();
            _videoBitmap = null;
            _deviceContext?.Dispose();
            _deviceContext = null;
            _d2dDevice?.Dispose();
            _d2dDevice = null;
            _converter?.Dispose();
            _converter = null;
        }

        Graphics.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
}
