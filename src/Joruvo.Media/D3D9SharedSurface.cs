using System.Runtime.InteropServices;
using Vortice.Direct3D9;

namespace Joruvo.Media;

/// <summary>
/// D3D9Ex device plus a texture created from the D3D11 shared BGRA texture. WPF's
/// <see cref="System.Windows.Media.Imaging.D3DImage"/> can display that surface directly.
/// All members must be used from the UI thread.
/// </summary>
internal sealed class D3D9SharedSurface : IDisposable
{
    private readonly IDirect3D9Ex _d3d9;
    private readonly IDirect3DDevice9Ex _device;
    private IDirect3DTexture9? _texture;
    private IDirect3DSurface9? _surface;

    public D3D9SharedSurface()
    {
        _d3d9 = D3D9.Direct3DCreate9Ex()
            ?? throw new NotSupportedException("Direct3D 9Ex is not available on this system.");

        var presentParameters = new PresentParameters
        {
            Windowed = true,
            SwapEffect = SwapEffect.Discard,
            DeviceWindowHandle = GetDesktopWindow(),
            PresentationInterval = PresentInterval.Immediate,
            BackBufferWidth = 1,
            BackBufferHeight = 1,
            BackBufferFormat = Format.A8R8G8B8,
            BackBufferCount = 1,
        };

        try
        {
            _device = _d3d9.CreateDeviceEx(
                0,
                DeviceType.Hardware,
                IntPtr.Zero,
                CreateFlags.HardwareVertexProcessing | CreateFlags.Multithreaded | CreateFlags.FpuPreserve,
                presentParameters);
        }
        catch (Exception ex)
        {
            _d3d9.Dispose();
            throw new NotSupportedException("Failed to create the Direct3D 9Ex device for D3DImage.", ex);
        }
    }

    public IntPtr SurfacePointer => _surface?.NativePointer ?? IntPtr.Zero;

    public void Bind(IntPtr sharedHandle, int width, int height)
    {
        ReleaseTexture();

        var handle = sharedHandle;
        _texture = _device.CreateTexture(
            (uint)width,
            (uint)height,
            1,
            Usage.RenderTarget,
            Format.A8R8G8B8,
            Pool.Default,
            ref handle);
        _surface = _texture.GetSurfaceLevel(0);
    }

    private void ReleaseTexture()
    {
        _surface?.Dispose();
        _surface = null;
        _texture?.Dispose();
        _texture = null;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    public void Dispose()
    {
        ReleaseTexture();
        _device.Dispose();
        _d3d9.Dispose();
    }
}
