using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using SharpGen.Runtime;

namespace Joruvo.Media;

/// <summary>D3D11 device shared by the decoder (D3D11VA) and the video processor renderer.</summary>
public sealed class GraphicsDevice : IDisposable
{
    private GraphicsDevice(ID3D11Device device, ID3D11DeviceContext context, FeatureLevel featureLevel, string adapterName)
    {
        Device = device;
        Context = context;
        FeatureLevel = featureLevel;
        AdapterName = adapterName;
    }

    public ID3D11Device Device { get; }

    public ID3D11DeviceContext Context { get; }

    public FeatureLevel FeatureLevel { get; }

    public string AdapterName { get; }

    public static GraphicsDevice Create()
    {
        var flags = DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport;
        var levels = new[]
        {
            FeatureLevel.Level_11_1,
            FeatureLevel.Level_11_0,
            FeatureLevel.Level_10_1,
            FeatureLevel.Level_10_0,
        };

        ID3D11Device device;
        try
        {
            device = D3D11.D3D11CreateDevice(DriverType.Hardware, flags, levels);
        }
        catch (SharpGenException)
        {
            device = D3D11.D3D11CreateDevice(DriverType.Warp, flags, levels);
        }

        var context = device.ImmediateContext;
        var adapterName = "unknown";
        try
        {
            using var dxgiDevice = device.QueryInterface<IDXGIDevice>();
            using var adapter = dxgiDevice.GetAdapter();
            var description = adapter.Description;
            if (!string.IsNullOrWhiteSpace(description.Description))
            {
                adapterName = description.Description.Trim();
            }
        }
        catch
        {
            // Adapter name is diagnostic only.
        }

        return new GraphicsDevice(device, context, device.FeatureLevel, adapterName);
    }

    public void Dispose()
    {
        Context.Dispose();
        Device.Dispose();
    }
}
