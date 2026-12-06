using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;
using SharpGen.Runtime;
using Vortice;
using Vortice.Direct3D11;
using Vortice.DXGI;
using ID3D11Texture2D = Vortice.Direct3D11.ID3D11Texture2D;
using ID3D11VideoContext = Vortice.Direct3D11.ID3D11VideoContext;
using ID3D11VideoDevice = Vortice.Direct3D11.ID3D11VideoDevice;

namespace Joruvo.Media;

/// <summary>
/// Converts decoded NV12 frames into a shared BGRA texture with the D3D11 video processor
/// (colour-space conversion and scaling are done by the driver, no HLSL shader needed).
/// Hardware frames are consumed zero-copy; software frames can be uploaded via
/// <see cref="UploadBgra"/>.
/// </summary>
public sealed unsafe class VideoProcessorConverter : IDisposable
{
    private readonly GraphicsDevice _graphics;
    private readonly ID3D11VideoDevice _videoDevice;
    private readonly ID3D11VideoContext _videoContext;
    private readonly ID3D11Texture2D _output;
    private readonly ID3D11VideoProcessorEnumerator _enumerator;
    private readonly ID3D11VideoProcessor _processor;
    private readonly ID3D11VideoProcessorOutputView _outputView;
    private readonly Dictionary<(IntPtr Texture, int Slice), ID3D11VideoProcessorInputView> _inputViews = new();

    private bool _disposed;

    public VideoProcessorConverter(GraphicsDevice graphics, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(graphics);
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Video size must be positive.");
        }

        _graphics = graphics;
        Width = width;
        Height = height;

        _videoDevice = graphics.Device.QueryInterface<ID3D11VideoDevice>();
        _videoContext = graphics.Context.QueryInterface<ID3D11VideoContext>();

        var textureDescription = new Texture2DDescription
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Default,
            BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            CPUAccessFlags = CpuAccessFlags.None,
            MiscFlags = ResourceOptionFlags.Shared,
        };
        _output = graphics.Device.CreateTexture2D(textureDescription);

        using (var resource = _output.QueryInterface<IDXGIResource>())
        {
            SharedHandle = resource.SharedHandle;
        }

        var content = new VideoProcessorContentDescription
        {
            InputFrameFormat = VideoFrameFormat.Progressive,
            InputFrameRate = new Rational(60, 1),
            InputWidth = (uint)width,
            InputHeight = (uint)height,
            OutputFrameRate = new Rational(60, 1),
            OutputWidth = (uint)width,
            OutputHeight = (uint)height,
            Usage = VideoUsage.PlaybackNormal,
        };

        _enumerator = _videoDevice.CreateVideoProcessorEnumerator(content);
        _processor = _videoDevice.CreateVideoProcessor(_enumerator, 0);

        var outputViewDescription = new VideoProcessorOutputViewDescription
        {
            ViewDimension = VideoProcessorOutputViewDimension.Texture2D,
            Texture2D = new Texture2DVideoProcessorOutputView { MipSlice = 0 },
        };
        _outputView = _videoDevice.CreateVideoProcessorOutputView(_output, _enumerator, outputViewDescription);

        _videoContext.VideoProcessorSetStreamFrameFormat(_processor, 0, VideoFrameFormat.Progressive);
        _videoContext.VideoProcessorSetOutputTargetRect(
            _processor,
            new RawBool(true),
            new RawRect(0, 0, width, height));
        _videoContext.VideoProcessorSetStreamDestRect(
            _processor,
            0,
            new RawBool(true),
            new RawRect(0, 0, width, height));

        SetColorSpace(bt709: height >= 720, limitedRange: true);
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>D3D11 shared handle of the BGRA output texture (for D3D9Ex / D3DImage).</summary>
    public IntPtr SharedHandle { get; }

    /// <summary>
    /// The BGRA output texture itself (owned by the converter; do not dispose). The swap-chain
    /// presenter binds it to a Direct2D bitmap for GPU scaling and HUD composition.
    /// </summary>
    public ID3D11Texture2D OutputTexture => _output;

    public bool IsHardwareFrame(AVFrame* frame) => frame->format == (int)AVPixelFormat.AV_PIX_FMT_D3D11;

    public void SetColorSpace(bool bt709, bool limitedRange)
    {
        var colorSpace = new VideoProcessorColorSpace
        {
            Usage = 0,
            RGB_Range = 0,
            YCbCr_Matrix = (uint)(bt709 ? 1 : 0),
            YCbCr_xvYCC = 0,
            Nominal_Range = (uint)(limitedRange ? 0 : 1),
        };

        _videoContext.VideoProcessorSetStreamColorSpace(_processor, 0, colorSpace);
        _videoContext.VideoProcessorSetOutputColorSpace(_processor, colorSpace);
    }

    /// <summary>Converts one decoded D3D11VA frame into the shared BGRA texture.</summary>
    public void Render(AVFrame* frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (frame is null)
        {
            throw new ArgumentNullException(nameof(frame));
        }

        var texturePointer = (IntPtr)frame->data[0];
        var slice = (int)(nint)frame->data[1];
        var inputView = GetInputView(texturePointer, slice);

        var sourceWidth = Math.Min(frame->width, Width);
        var sourceHeight = Math.Min(frame->height, Height);
        _videoContext.VideoProcessorSetStreamSourceRect(
            _processor,
            0,
            new RawBool(true),
            new RawRect(0, 0, sourceWidth, sourceHeight));

        var stream = new VideoProcessorStream
        {
            Enable = new RawBool(true),
            OutputIndex = 0,
            InputFrameOrField = 0,
            InputSurface = inputView,
        };

        var result = _videoContext.VideoProcessorBlt(_processor, _outputView, 0, new[] { stream });
        result.CheckError();
    }

    /// <summary>Copies a CPU BGRA frame into the shared texture (software decode fallback).</summary>
    public void UploadBgra(ReadOnlySpan<byte> bgra, int rowPitch)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _graphics.Context.UpdateSubresource(bgra, _output, 0, (uint)rowPitch, 0);
    }

    /// <summary>Reads the BGRA texture back and writes a bottom-up 32-bit BMP (diagnostics).</summary>
    public void SaveBmp(string path)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var description = new Texture2DDescription
        {
            Width = (uint)Width,
            Height = (uint)Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceOptionFlags.None,
        };

        using var staging = _graphics.Device.CreateTexture2D(description);
        _graphics.Context.CopyResource(staging, _output);
        var mapped = _graphics.Context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            WriteBmp(path, mapped.DataPointer, (int)mapped.RowPitch);
        }
        finally
        {
            _graphics.Context.Unmap(staging, 0);
        }
    }

    private ID3D11VideoProcessorInputView GetInputView(IntPtr texturePointer, int slice)
    {
        var key = (texturePointer, slice);
        if (_inputViews.TryGetValue(key, out var cached))
        {
            return cached;
        }

        Marshal.AddRef(texturePointer);
        using var texture = new ID3D11Texture2D(texturePointer);
        var description = new VideoProcessorInputViewDescription
        {
            FourCC = 0,
            ViewDimension = VideoProcessorInputViewDimension.Texture2D,
            Texture2D = new Texture2DVideoProcessorInputView
            {
                MipSlice = 0,
                ArraySlice = (uint)slice,
            },
        };

        var view = _videoDevice.CreateVideoProcessorInputView(texture, _enumerator, description);
        _inputViews[key] = view;
        return view;
    }

    private void WriteBmp(string path, IntPtr data, int rowPitch)
    {
        var rowSize = Width * 4;
        var pixelBytes = rowSize * Height;
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);

        writer.Write((byte)'B');
        writer.Write((byte)'M');
        writer.Write(14 + 40 + pixelBytes);
        writer.Write(0);
        writer.Write(14 + 40);

        writer.Write(40);
        writer.Write(Width);
        writer.Write(Height);
        writer.Write((short)1);
        writer.Write((short)32);
        writer.Write(0);
        writer.Write(pixelBytes);
        writer.Write(2835);
        writer.Write(2835);
        writer.Write(0);
        writer.Write(0);

        var row = new byte[rowSize];
        for (var y = Height - 1; y >= 0; y--)
        {
            Marshal.Copy(IntPtr.Add(data, y * rowPitch), row, 0, rowSize);
            writer.Write(row);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var view in _inputViews.Values)
        {
            view.Dispose();
        }

        _inputViews.Clear();
        _outputView.Dispose();
        _processor.Dispose();
        _enumerator.Dispose();
        _output.Dispose();
        _videoContext.Dispose();
        _videoDevice.Dispose();
    }
}
