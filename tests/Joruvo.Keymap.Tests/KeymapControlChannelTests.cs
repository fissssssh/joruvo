using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Joruvo.Core.Protocol;
using Joruvo.Core.Session;
using Joruvo.Input;

namespace Joruvo.Keymap.Tests;

/// <summary>End-to-end M5 → M4: a keymap tap must produce the exact scrcpy touch bytes on TCP.</summary>
public sealed class KeymapControlChannelTests
{
    [Fact]
    public async Task KeymapTap_WritesTouchDownAndUpOverControlChannel()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;

        var acceptTask = listener.AcceptTcpClientAsync();
        using var peer = new TcpClient();
        await peer.ConnectAsync(endpoint.Address, endpoint.Port);
        using var server = await acceptTask;

        await using var channel = new ControlChannel(server);
        var sink = new ControlChannelSink(channel);
        var profile = KeymapTestKit.Compile("""
        {
          "version": 1,
          "name": "tcp",
          "randomOffset": false,
          "bindings": [
            { "key": "Space", "type": "tap", "at": [0.5, 0.5], "duration": 50, "hold": true }
          ]
        }
        """);

        var runtime = new KeymapRuntime(sink);
        runtime.SetProfile(profile);
        runtime.SetFrameSize(100, 100);

        var stream = peer.GetStream();
        Assert.True(runtime.KeyDown(KeymapTestKit.Vk("Space"), KeymapModifiers.None));

        var down = new byte[32];
        await stream.ReadExactlyAsync(down).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal((byte)ControlMessageType.InjectTouchEvent, down[0]);
        Assert.Equal((byte)MotionAction.Down, down[1]);
        Assert.Equal(0UL, BinaryPrimitives.ReadUInt64BigEndian(down.AsSpan(2)));
        Assert.Equal(50, BinaryPrimitives.ReadInt32BigEndian(down.AsSpan(10)));
        Assert.Equal(50, BinaryPrimitives.ReadInt32BigEndian(down.AsSpan(14)));
        Assert.Equal(100, BinaryPrimitives.ReadUInt16BigEndian(down.AsSpan(18)));
        Assert.Equal(100, BinaryPrimitives.ReadUInt16BigEndian(down.AsSpan(20)));

        Assert.True(runtime.KeyUp(KeymapTestKit.Vk("Space"), KeymapModifiers.None));
        var up = new byte[32];
        await stream.ReadExactlyAsync(up).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal((byte)ControlMessageType.InjectTouchEvent, up[0]);
        Assert.Equal((byte)MotionAction.Up, up[1]);
        Assert.Equal(0UL, BinaryPrimitives.ReadUInt64BigEndian(up.AsSpan(2)));

        runtime.Dispose();
        peer.Dispose();
        listener.Stop();
    }
}
