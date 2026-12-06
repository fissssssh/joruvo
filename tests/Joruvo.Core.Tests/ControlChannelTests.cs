using System.Net;
using System.Net.Sockets;
using Joruvo.Core.Protocol;
using Joruvo.Core.Session;

namespace Joruvo.Core.Tests;

public sealed class ControlChannelTests
{
    [Fact]
    public async Task TouchDown_WritesGoldenMessageOverTcp()
    {
        var (channel, peer, listener) = await CreatePairAsync();
        await using (channel)
        {
            // Regression: unbounded ChannelReader<T>.Count throws NotSupportedException.
            Assert.Equal(0, channel.PendingMessages);

            channel.TouchDown(0, 100, 200, 1080, 1920);

            var buffer = new byte[32];
            await peer.GetStream().ReadExactlyAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(2));

            Assert.Equal((byte)ControlMessageType.InjectTouchEvent, buffer[0]);
            Assert.Equal((byte)MotionAction.Down, buffer[1]);
            Assert.Equal(100, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(10)));
            Assert.Equal(200, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(buffer.AsSpan(14)));
            Assert.Equal(1080, System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(18)));
            Assert.Equal(1920, System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(20)));
            Assert.Equal(0xFFFF, System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(22)));
            Assert.Equal(0u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(24)));
            Assert.Equal(0u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(28)));
        }

        peer.Dispose();
        listener.Stop();
    }

    [Fact]
    public async Task DeviceMessage_IsRaisedFromControlSocket()
    {
        var (channel, peer, listener) = await CreatePairAsync();
        await using (channel)
        {
            var received = new TaskCompletionSource<DeviceMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            channel.DeviceMessageReceived += message => received.TrySetResult(message);

            await peer.GetStream().WriteAsync(new byte[] { 0, 0, 0, 0, 3, (byte)'a', (byte)'b', (byte)'c' });

            var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(2));
            var clipboard = Assert.IsType<ClipboardMessage>(message);
            Assert.Equal("abc", clipboard.Text);
        }

        peer.Dispose();
        listener.Stop();
    }

    [Fact]
    public async Task Command_WritesASingleByte()
    {
        var (channel, peer, listener) = await CreatePairAsync();
        await using (channel)
        {
            channel.ExpandNotificationPanel();

            var buffer = new byte[1];
            await peer.GetStream().ReadExactlyAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal((byte)ControlMessageType.ExpandNotificationPanel, buffer[0]);
        }

        peer.Dispose();
        listener.Stop();
    }

    [Fact]
    public async Task DeviceClose_RaisesFaulted()
    {
        var (channel, peer, listener) = await CreatePairAsync();
        await using (channel)
        {
            var faulted = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
            channel.Faulted += exception => faulted.TrySetResult(exception);

            peer.Close();

            var exception = await faulted.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(channel.IsFaulted);
            Assert.IsType<IOException>(exception);
        }

        listener.Stop();
    }

    [Fact]
    public async Task InputSink_WritesTheExpectedMessageSequence()
    {
        var (channel, peer, listener) = await CreatePairAsync();
        await using (channel)
        {
            var sink = new Joruvo.Input.ControlChannelSink(channel);
            var stream = peer.GetStream();

            sink.Touch(MotionAction.Down, -1, 10, 20, 100, 200, MotionButton.Primary, MotionButton.Primary, false);
            var touch = new byte[32];
            await stream.ReadExactlyAsync(touch).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal((byte)ControlMessageType.InjectTouchEvent, touch[0]);
            Assert.Equal((byte)MotionAction.Down, touch[1]);

            sink.Key(KeyEventAction.Down, AndroidKeyCode.A, 2, MetaState.ShiftOn);
            var key = new byte[14];
            await stream.ReadExactlyAsync(key).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal((byte)ControlMessageType.InjectKeyCode, key[0]);
            Assert.Equal(AndroidKeyCode.A, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(key.AsSpan(2)));
            Assert.Equal(2u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(key.AsSpan(6)));

            sink.Scroll(10, 20, 100, 200, 0, 1);
            var scroll = new byte[21];
            await stream.ReadExactlyAsync(scroll).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal((byte)ControlMessageType.InjectScrollEvent, scroll[0]);
            Assert.Equal(0x08, scroll[15]);

            sink.Back(KeyEventAction.Down);
            var back = new byte[2];
            await stream.ReadExactlyAsync(back).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal([(byte)ControlMessageType.BackOrScreenOn, 0x00], back);

            sink.Command(ControlMessageType.RotateDevice);
            var command = new byte[1];
            await stream.ReadExactlyAsync(command).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal((byte)ControlMessageType.RotateDevice, command[0]);

            sink.SetClipboard(7, paste: true, "hi");
            var clipboard = new byte[16];
            await stream.ReadExactlyAsync(clipboard).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal((byte)ControlMessageType.SetClipboard, clipboard[0]);
            Assert.Equal(1, clipboard[9]);
        }

        peer.Dispose();
        listener.Stop();
    }

    private static async Task<(ControlChannel Channel, TcpClient Peer, TcpListener Listener)> CreatePairAsync()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;

        var acceptTask = listener.AcceptTcpClientAsync();
        var peer = new TcpClient();
        await peer.ConnectAsync(endpoint.Address, endpoint.Port);
        var server = await acceptTask;

        return (new ControlChannel(server), peer, listener);
    }
}
