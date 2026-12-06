using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FFmpeg.AutoGen;

namespace Joruvo.Media;

/// <summary>
/// WPF video presenter: decodes/renders into a D3D11 BGRA texture and exposes it as a
/// <see cref="D3DImage"/>. Call <see cref="Render"/> from the media thread; the presenter
/// marshals the D3DImage update to its dispatcher.
/// </summary>
public sealed unsafe class D3DImageVideoPresenter : IVideoPresenter
{
    private readonly Dispatcher _dispatcher;
    private readonly D3DImage _image;
    private readonly D3D9SharedSurface? _surface;
    private readonly SoftwareFrameUploader _softwareUploader = new();
    private readonly object _gpuLock = new();

    private VideoProcessorConverter? _converter;
    private int _width;
    private int _height;
    private int _pendingPresent;
    private long _presentedFrames;
    private bool _disposed;
    private bool _frontBufferAvailable = true;
    private string? _pendingSnapshot;

    public D3DImageVideoPresenter()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        if ((RenderCapability.Tier >> 16) < 2)
        {
            throw new NotSupportedException(
                "WPF render tier is below 2 (software rendering); D3DImage video is unavailable.");
        }

        Graphics = GraphicsDevice.Create();
        _image = new D3DImage();
        _image.IsFrontBufferAvailableChanged += OnFrontBufferAvailableChanged;
        _surface = new D3D9SharedSurface();
    }

    /// <summary>D3D11 device shared with the decoder.</summary>
    public GraphicsDevice Graphics { get; }

    public ImageSource ImageSource => _image;

    public int VideoWidth => Volatile.Read(ref _width);

    public int VideoHeight => Volatile.Read(ref _height);

    public long PresentedFrames => Interlocked.Read(ref _presentedFrames);

    public Action<string>? Log { get; set; }

    public event Action<Exception>? Faulted;

    /// <summary>Raised on the UI thread after a frame was handed to WPF.</summary>
    public event Action? FramePresented;

    /// <summary>Raised on the media thread after a snapshot BMP was written.</summary>
    public event Action<string>? SnapshotSaved;

    /// <summary>Raised on the media thread when writing a snapshot failed.</summary>
    public event Action<string, Exception>? SnapshotFailed;

    /// <summary>Converts one decoded hardware frame into the shared surface (media thread).</summary>
    public void Render(AVFrame* frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureSize(frame->width, frame->height);

        lock (_gpuLock)
        {
            if (_disposed)
            {
                return;
            }

            _converter!.Render(frame);
            ProcessSnapshotLocked();
        }

        QueuePresent();
    }

    /// <summary>Converts one software frame (YUV420P/NV12/… into the shared surface.</summary>
    public void RenderSoftware(AVFrame* frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        EnsureSize(frame->width, frame->height);

        lock (_gpuLock)
        {
            if (_disposed)
            {
                return;
            }

            _softwareUploader.Upload(_converter!, frame);
            ProcessSnapshotLocked();
        }

        QueuePresent();
    }

    /// <summary>
    /// Requests a BMP snapshot of the next rendered frame. The read-back happens on the media
    /// thread while it owns the GPU context, so it can never race with decoding.
    /// </summary>
    public void RequestSnapshot(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Interlocked.Exchange(ref _pendingSnapshot, path);
    }

    private void ProcessSnapshotLocked()
    {
        var path = Interlocked.Exchange(ref _pendingSnapshot, null);
        if (path is null)
        {
            return;
        }

        try
        {
            _converter?.SaveBmp(path);
            SnapshotSaved?.Invoke(path);
        }
        catch (Exception ex)
        {
            SnapshotFailed?.Invoke(path, ex);
        }
    }

    /// <summary>
    /// Processes a pending snapshot when no further frames will arrive (stream ended).
    /// Called on the decode thread after the packet loop stops.
    /// </summary>
    public void FlushSnapshotRequest()
    {
        if (_disposed)
        {
            return;
        }

        lock (_gpuLock)
        {
            ProcessSnapshotLocked();
        }
    }

    private void EnsureSize(int width, int height)
    {
        if (Volatile.Read(ref _width) == width && Volatile.Read(ref _height) == height)
        {
            return;
        }

        _dispatcher.Invoke(() => Resize(width, height));
    }

    private void Resize(int width, int height)
    {
        if (_disposed || (_width == width && _height == height))
        {
            return;
        }

        VideoProcessorConverter? old;
        lock (_gpuLock)
        {
            old = _converter;
            _converter = new VideoProcessorConverter(Graphics, width, height);
            _width = width;
            _height = height;
        }

        try
        {
            _surface!.Bind(_converter.SharedHandle, width, height);
            _image.Lock();
            try
            {
                _image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, _surface.SurfacePointer, true);
                _image.AddDirtyRect(new Int32Rect(0, 0, width, height));
            }
            finally
            {
                _image.Unlock();
            }

            Log?.Invoke($"video surface: {width}x{height} (D3DImage)");
        }
        catch (Exception ex)
        {
            Faulted?.Invoke(ex);
            throw;
        }
        finally
        {
            lock (_gpuLock)
            {
                old?.Dispose();
            }
        }
    }

    private void QueuePresent()
    {
        if (Volatile.Read(ref _disposed))
        {
            return;
        }

        if (Interlocked.Exchange(ref _pendingPresent, 1) != 0)
        {
            return;
        }

        try
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(Present));
        }
        catch (InvalidOperationException)
        {
            // Dispatcher is shutting down.
            Interlocked.Exchange(ref _pendingPresent, 0);
        }
    }

    private void Present()
    {
        Interlocked.Exchange(ref _pendingPresent, 0);
        if (_disposed || _width <= 0 || _height <= 0)
        {
            return;
        }

        try
        {
            if (!_frontBufferAvailable)
            {
                return;
            }

            _image.Lock();
            try
            {
                _image.AddDirtyRect(new Int32Rect(0, 0, _width, _height));
            }
            finally
            {
                _image.Unlock();
            }

            Interlocked.Increment(ref _presentedFrames);
            FramePresented?.Invoke();
        }
        catch (Exception ex)
        {
            Faulted?.Invoke(ex);
        }
    }

    private void OnFrontBufferAvailableChanged(object? sender, DependencyPropertyChangedEventArgs e)
    {
        _frontBufferAvailable = _image.IsFrontBufferAvailable;
        if (_frontBufferAvailable && _surface?.SurfacePointer is { } pointer && pointer != IntPtr.Zero)
        {
            try
            {
                _image.Lock();
                try
                {
                    _image.SetBackBuffer(D3DResourceType.IDirect3DSurface9, pointer, true);
                    _image.AddDirtyRect(new Int32Rect(0, 0, _width, _height));
                }
                finally
                {
                    _image.Unlock();
                }
            }
            catch (Exception ex)
            {
                Faulted?.Invoke(ex);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _image.IsFrontBufferAvailableChanged -= OnFrontBufferAvailableChanged;

        lock (_gpuLock)
        {
            _softwareUploader.Dispose();
            _converter?.Dispose();
            _converter = null;
        }

        _surface?.Dispose();
        Graphics.Dispose();
    }
}

