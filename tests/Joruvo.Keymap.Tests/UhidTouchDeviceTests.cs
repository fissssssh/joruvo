using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Joruvo.Core.Protocol;
using Joruvo.Core.Session;
using Joruvo.Input;

namespace Joruvo.Keymap.Tests;

/// <summary>
/// Unit tests for the virtual UHID touch screen: descriptor shape, 61-byte full reports, contact
/// pool, coordinate/rotation mapping and the input-sink wiring. No device is required.
/// </summary>
public sealed class UhidTouchDeviceTests
{
    [Fact]
    public void Descriptor_IsWin7StyleTenContactTouchScreenWithoutFeatureReports()
    {
        var descriptor = UhidTouchDevice.Descriptor.ToArray();
        var summary = HidSummary.Parse(descriptor);

        Assert.Equal(1, summary.ApplicationCollections);
        Assert.Equal(UhidTouchDevice.MaxContacts, summary.LogicalCollections);
        Assert.Equal(new[] { (int)UhidTouchDevice.ReportId }, summary.ReportIds);
        Assert.Equal(0, summary.FeatureOrOutputReports);
        Assert.Equal(1, summary.Count(0x0D, 0x04)); // Touch Screen
        Assert.Equal(10, summary.Count(0x0D, 0x51)); // Contact Identifier
        Assert.Equal(10, summary.Count(0x0D, 0x42)); // Tip Switch
        Assert.Equal(10, summary.Count(0x01, 0x30)); // X
        Assert.Equal(10, summary.Count(0x01, 0x31)); // Y
        Assert.Equal(0, summary.Count(0x0D, 0x55)); // Contact Count Maximum is forbidden
        Assert.Equal(50, summary.InputReports); // id, tip, padding, X, Y per contact
        Assert.True(descriptor.Length < ScrcpyProtocol.UhidMaxDescriptorSize);
    }

    [Fact]
    public void CreateAndDestroy_SendUhidMessagesThroughTransport()
    {
        var transport = new RecordingTransport();
        var device = new UhidTouchDevice(transport);

        Assert.False(device.IsCreated);
        Assert.True(device.Create());
        Assert.True(device.IsCreated);

        var create = Assert.Single(transport.Creates);
        Assert.Equal(UhidTouchDevice.DeviceId, create.Id);
        Assert.Equal(UhidTouchDevice.VendorId, create.VendorId);
        Assert.Equal(UhidTouchDevice.ProductId, create.ProductId);
        Assert.Equal(UhidTouchDevice.DeviceName, create.Name);
        Assert.Equal(UhidTouchDevice.Descriptor.ToArray(), create.Descriptor);
        Assert.False(device.Create());
        Assert.Single(transport.Creates);

        Assert.True(device.Destroy());
        Assert.False(device.IsCreated);
        Assert.Equal(new[] { UhidTouchDevice.DeviceId }, transport.Destroys);
        Assert.False(device.Destroy());
        Assert.Single(transport.Destroys);
    }

    [Fact]
    public void TouchBeforeCreate_IsIgnored()
    {
        var transport = new RecordingTransport();
        var device = new UhidTouchDevice(transport);

        Assert.False(Down(device, 0, 50, 50));
        Assert.Empty(transport.Inputs);
    }

    [Fact]
    public void SingleContact_DownMoveUp_ProducesGoldenFullReports()
    {
        var (device, transport) = NewCreatedDevice();

        Assert.True(Down(device, 0, 0, 0));
        Assert.True(Move(device, 0, 50, 50));
        Assert.True(Up(device, 0, 50, 50));

        Assert.Equal(3, transport.Inputs.Count);

        var down = transport.Inputs[0].Report;
        var downExpected = EmptyReport();
        downExpected[2] = 1; // tip of contact 0
        Assert.Equal(UhidTouchDevice.ReportSize, down.Length);
        Assert.Equal(downExpected, down);

        var move = transport.Inputs[1].Report;
        var moveExpected = EmptyReport();
        moveExpected[2] = 1; // the finger is still down
        moveExpected[3] = 0xA4; // X = 50 * 32767 / 99 = 16548, little-endian
        moveExpected[4] = 0x40;
        moveExpected[5] = 0xA4;
        moveExpected[6] = 0x40;
        Assert.Equal(moveExpected, move);
        Assert.True(transport.Inputs[1].Droppable);

        var upExpected = (byte[])moveExpected.Clone();
        upExpected[2] = 0; // released
        var up = transport.Inputs[2].Report;
        Assert.Equal(upExpected, up);
        Assert.False(transport.Inputs[2].Droppable);
    }

    [Fact]
    public void TwoContacts_ReportBothTipsAndCoordinates()
    {
        var (device, transport) = NewCreatedDevice();

        Assert.True(Down(device, 0, 0, 0));
        Assert.True(Down(device, 1, 99, 99));

        var report = transport.Inputs[^1].Report;
        Assert.Equal(0, Contact(report, 0).Id);
        Assert.Equal(1, Contact(report, 0).Tip);
        Assert.Equal(0, Contact(report, 0).X);
        Assert.Equal(0, Contact(report, 0).Y);
        Assert.Equal(1, Contact(report, 1).Id);
        Assert.Equal(1, Contact(report, 1).Tip);
        Assert.Equal(UhidTouchDevice.CoordinateMaximum, Contact(report, 1).X);
        Assert.Equal(UhidTouchDevice.CoordinateMaximum, Contact(report, 1).Y);
        Assert.Equal(0, Contact(report, 2).Tip);
    }

    [Fact]
    public void TenContacts_AreAllReported_AndAnEleventhIsDropped()
    {
        var (device, transport) = NewCreatedDevice();

        for (var pointer = 0; pointer < UhidTouchDevice.MaxContacts; pointer++)
        {
            Assert.True(Down(device, pointer, pointer * 10, pointer * 10));
        }

        var report = transport.Inputs[^1].Report;
        for (var contact = 0; contact < UhidTouchDevice.MaxContacts; contact++)
        {
            Assert.Equal(contact, Contact(report, contact).Id);
            Assert.Equal(1, Contact(report, contact).Tip);
        }

        // The pool is full: a negative mouse pointer cannot allocate another contact.
        Assert.False(Down(device, -1, 50, 50));
        Assert.Equal(UhidTouchDevice.MaxContacts, transport.Inputs.Count);
    }

    [Fact]
    public void ContactPool_ReusesTheLowestFreedSlot()
    {
        var (device, transport) = NewCreatedDevice();
        for (var pointer = 0; pointer < UhidTouchDevice.MaxContacts; pointer++)
        {
            Assert.True(Down(device, pointer, pointer * 5, pointer * 5));
        }

        Assert.True(Up(device, 3, 15, 15));
        Assert.Equal(0, Contact(transport.Inputs[^1].Report, 3).Tip);
        Assert.Equal(11, transport.Inputs.Count);

        // A negative pointer (mouse) gets the lowest free contact, which is slot 3.
        Assert.True(Down(device, -1, 25, 25));
        var reused = transport.Inputs[^1].Report;
        Assert.Equal(3, Contact(reused, 3).Id);
        Assert.Equal(1, Contact(reused, 3).Tip);

        // The other nine keymap contacts are still down.
        for (var contact = 0; contact < UhidTouchDevice.MaxContacts; contact++)
        {
            Assert.Equal(1, Contact(reused, contact).Tip);
        }

        Assert.True(Up(device, -1, 25, 25));
        Assert.Equal(0, Contact(transport.Inputs[^1].Report, 3).Tip);
    }

    [Fact]
    public void KeymapPointer_FallsBackToAFreeContactWhenTheMouseOwnsItsSlot()
    {
        var (device, transport) = NewCreatedDevice();

        // The mouse pointer is negative, so it takes the lowest free contact (0).
        Assert.True(Down(device, -1, 10, 10));

        // Keymap pointer 0 cannot use contact 0; it takes the next free contact instead of dropping.
        Assert.True(Down(device, 0, 50, 50));
        var report = transport.Inputs[^1].Report;
        Assert.Equal(1, Contact(report, 0).Tip);
        Assert.Equal(1, Contact(report, 1).Tip);
        Assert.Equal(1, Contact(report, 1).Id);

        Assert.True(Up(device, 0, 50, 50));
        Assert.Equal(0, Contact(transport.Inputs[^1].Report, 1).Tip);
        Assert.Equal(1, Contact(transport.Inputs[^1].Report, 0).Tip);
    }

    [Fact]
    public void PressJitter_AlternatesZeroAndOneLogicalUnit()
    {
        var (device, transport) = NewCreatedDevice();

        Assert.True(Down(device, 0, 50, 50));
        Assert.True(Up(device, 0, 50, 50));
        Assert.True(Down(device, 0, 50, 50));
        Assert.True(Up(device, 0, 50, 50));
        Assert.True(Down(device, 0, 50, 50));

        var first = Contact(transport.Inputs[0].Report, 0);
        var second = Contact(transport.Inputs[2].Report, 0);
        var third = Contact(transport.Inputs[4].Report, 0);

        Assert.Equal(16_548, first.X);
        Assert.Equal(16_548, first.Y);
        Assert.Equal(16_549, second.X);
        Assert.Equal(16_549, second.Y);
        Assert.Equal(16_548, third.X);
        Assert.Equal(16_548, third.Y);
    }

    [Theory]
    [InlineData(0, 0, 0, 0, 0)]
    [InlineData(90, 0, 0, 32767, 0)]
    [InlineData(180, 0, 0, 32767, 32767)]
    [InlineData(270, 0, 0, 0, 32767)]
    [InlineData(0, 199, 0, 32767, 0)]
    [InlineData(90, 199, 0, 32767, 32767)]
    [InlineData(180, 199, 0, 0, 32767)]
    [InlineData(270, 199, 0, 0, 0)]
    public void Rotation_MapsCurrentFrameCornersToNaturalOrientation(
        int rotation,
        int frameX,
        int frameY,
        int expectedX,
        int expectedY)
    {
        var (device, transport) = NewCreatedDevice();
        device.SetDisplayRotation(rotation);

        Assert.True(Down(device, 0, frameX, frameY, frameWidth: 200, frameHeight: 100));

        var contact = Contact(transport.Inputs[^1].Report, 0);
        Assert.Equal(expectedX, contact.X);
        Assert.Equal(expectedY, contact.Y);
    }

    [Fact]
    public void Rotation90_UsesSwappedNaturalDimensionsForScaling()
    {
        var (device, transport) = NewCreatedDevice();
        device.SetDisplayRotation(90);

        // Current frame 200x100, point (199, 0) -> natural (99, 199) of a 100x200 device.
        // Scaling with the unswapped 200x100 frame would produce 16301 instead of 32767 for X.
        Assert.True(Down(device, 0, 199, 0, frameWidth: 200, frameHeight: 100));

        var contact = Contact(transport.Inputs[^1].Report, 0);
        Assert.Equal(UhidTouchDevice.CoordinateMaximum, contact.X);
        Assert.Equal(UhidTouchDevice.CoordinateMaximum, contact.Y);
    }

    [Theory]
    [InlineData(-90)]
    [InlineData(1)]
    [InlineData(45)]
    [InlineData(360)]
    public void SetDisplayRotation_RejectsUnsupportedAngles(int rotation)
    {
        var device = new UhidTouchDevice(new RecordingTransport());
        Assert.Throws<ArgumentOutOfRangeException>(() => device.SetDisplayRotation(rotation));
    }

    [Fact]
    public void UhidInputSink_DelegatesNonTouchMessagesAndRoutesTouchToUhid()
    {
        var fallback = new RecordingInputSink();
        var transport = new RecordingTransport();
        var sink = new UhidInputSink(fallback, new UhidTouchDevice(transport));

        Assert.True(sink.CreateDevice());
        Assert.True(sink.IsDeviceCreated);

        sink.Key(KeyEventAction.Down, AndroidKeyCode.Space, 2, MetaState.None);
        sink.Scroll(10, 20, 100, 200, 1, -2);
        sink.Back(KeyEventAction.Down);
        sink.GetClipboard(CopyKey.Copy);
        sink.Command(ControlMessageType.ExpandNotificationPanel);
        sink.SetDisplayPower(true);
        sink.SetClipboard(7, paste: true, "text");
        sink.Touch(
            MotionAction.Down,
            0,
            50,
            50,
            100,
            100,
            MotionButton.Primary,
            MotionButton.Primary,
            droppable: false);

        Assert.Contains(
            $"key {KeyEventAction.Down} {AndroidKeyCode.Space} repeat=2 meta=0",
            fallback.Events);
        Assert.Contains("scroll 10,20 100x200 h=1 v=-2", fallback.Events);
        Assert.Contains($"back {KeyEventAction.Down}", fallback.Events);
        Assert.Contains($"get-clipboard {CopyKey.Copy}", fallback.Events);
        Assert.Contains($"command {ControlMessageType.ExpandNotificationPanel}", fallback.Events);
        Assert.Contains("display-power True", fallback.Events);
        Assert.Contains("clipboard 7 paste=True \"text\"", fallback.Events);
        Assert.Empty(fallback.Touches("Down"));

        var input = Assert.Single(transport.Inputs);
        Assert.Equal(UhidTouchDevice.ReportSize, input.Report.Length);
        Assert.False(input.Droppable);
        Assert.True(sink.DestroyDevice());
        Assert.Single(transport.Destroys);
    }

    [Fact]
    public async Task UhidInputSink_ControlChannel_SendsCreateReportAndDestroy()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var endpoint = (IPEndPoint)listener.LocalEndpoint;

        var acceptTask = listener.AcceptTcpClientAsync();
        using var peer = new TcpClient();
        await peer.ConnectAsync(endpoint.Address, endpoint.Port);
        using var server = await acceptTask;

        await using var channel = new ControlChannel(server);
        var sink = new UhidInputSink(channel);
        var stream = peer.GetStream();

        Assert.True(sink.CreateDevice());
        var nameBytes = Encoding.UTF8.GetBytes(UhidTouchDevice.DeviceName);
        var descriptor = UhidTouchDevice.Descriptor.ToArray();
        var createLength = 10 + nameBytes.Length + descriptor.Length;
        var create = new byte[createLength];
        await stream.ReadExactlyAsync(create).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal((byte)ControlMessageType.UhidCreate, create[0]);
        Assert.Equal(UhidTouchDevice.DeviceId, BinaryPrimitives.ReadUInt16BigEndian(create.AsSpan(1)));
        Assert.Equal(UhidTouchDevice.VendorId, BinaryPrimitives.ReadUInt16BigEndian(create.AsSpan(3)));
        Assert.Equal(UhidTouchDevice.ProductId, BinaryPrimitives.ReadUInt16BigEndian(create.AsSpan(5)));
        Assert.Equal(nameBytes.Length, create[7]);
        Assert.Equal(UhidTouchDevice.DeviceName, Encoding.UTF8.GetString(create, 8, nameBytes.Length));
        Assert.Equal(
            descriptor.Length,
            BinaryPrimitives.ReadUInt16BigEndian(create.AsSpan(8 + nameBytes.Length)));
        Assert.Equal(descriptor, create[(10 + nameBytes.Length)..]);

        sink.SetDisplayRotation(90);
        sink.Touch(
            MotionAction.Down,
            0,
            0,
            0,
            200,
            100,
            MotionButton.Primary,
            MotionButton.Primary,
            droppable: false);
        var input = new byte[5 + UhidTouchDevice.ReportSize];
        await stream.ReadExactlyAsync(input).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal((byte)ControlMessageType.UhidInput, input[0]);
        Assert.Equal(UhidTouchDevice.DeviceId, BinaryPrimitives.ReadUInt16BigEndian(input.AsSpan(1)));
        Assert.Equal(UhidTouchDevice.ReportSize, BinaryPrimitives.ReadUInt16BigEndian(input.AsSpan(3)));
        var report = input[5..];
        Assert.Equal(UhidTouchDevice.ReportId, report[0]);
        Assert.Equal(0, report[1]); // contact id 0
        Assert.Equal(1, report[2]); // tip switch
        Assert.Equal(
            UhidTouchDevice.CoordinateMaximum,
            BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(3))); // X
        Assert.Equal(
            0,
            BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(5))); // Y

        Assert.True(sink.DestroyDevice());
        var destroy = new byte[3];
        await stream.ReadExactlyAsync(destroy).AsTask().WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal((byte)ControlMessageType.UhidDestroy, destroy[0]);
        Assert.Equal(UhidTouchDevice.DeviceId, BinaryPrimitives.ReadUInt16BigEndian(destroy.AsSpan(1)));

        peer.Dispose();
        listener.Stop();
    }

    private static (UhidTouchDevice Device, RecordingTransport Transport) NewCreatedDevice()
    {
        var transport = new RecordingTransport();
        var device = new UhidTouchDevice(transport);
        Assert.True(device.Create());
        return (device, transport);
    }

    private static bool Down(
        UhidTouchDevice device,
        long pointerId,
        int x,
        int y,
        int frameWidth = 100,
        int frameHeight = 100)
    {
        return device.Touch(
            MotionAction.Down,
            pointerId,
            x,
            y,
            frameWidth,
            frameHeight,
            droppable: false);
    }

    private static bool Move(UhidTouchDevice device, long pointerId, int x, int y)
    {
        return device.Touch(
            MotionAction.Move,
            pointerId,
            x,
            y,
            100,
            100,
            droppable: true);
    }

    private static bool Up(UhidTouchDevice device, long pointerId, int x, int y)
    {
        return device.Touch(
            MotionAction.Up,
            pointerId,
            x,
            y,
            100,
            100,
            droppable: false);
    }

    private static byte[] EmptyReport()
    {
        var report = new byte[UhidTouchDevice.ReportSize];
        report[0] = UhidTouchDevice.ReportId;
        for (var contact = 0; contact < UhidTouchDevice.MaxContacts; contact++)
        {
            report[1 + (contact * UhidTouchDevice.ContactReportSize)] = (byte)contact;
        }

        return report;
    }

    private static (int Id, int Tip, int X, int Y) Contact(byte[] report, int contact)
    {
        var offset = 1 + (contact * UhidTouchDevice.ContactReportSize);
        return (
            report[offset],
            report[offset + 1],
            BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(offset + 2)),
            BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(offset + 4)));
    }

    private sealed class RecordingTransport : IUhidTransport
    {
        public List<CreateCall> Creates { get; } = [];

        public List<(byte[] Report, bool Droppable)> Inputs { get; } = [];

        public List<ushort> Destroys { get; } = [];

        public void Create(
            ushort id,
            ushort vendorId,
            ushort productId,
            string name,
            ReadOnlySpan<byte> descriptor)
        {
            Creates.Add(new CreateCall(id, vendorId, productId, name, descriptor.ToArray()));
        }

        public void SendInput(ushort id, ReadOnlySpan<byte> data, bool droppable)
        {
            Inputs.Add((data.ToArray(), droppable));
        }

        public void Destroy(ushort id)
        {
            Destroys.Add(id);
        }

        public readonly record struct CreateCall(
            ushort Id,
            ushort VendorId,
            ushort ProductId,
            string Name,
            byte[] Descriptor);
    }

    /// <summary>Minimal HID report-descriptor item walker used to assert the descriptor shape.</summary>
    private sealed class HidSummary
    {
        public int ApplicationCollections { get; private set; }

        public int LogicalCollections { get; private set; }

        public List<int> ReportIds { get; } = [];

        public int FeatureOrOutputReports { get; private set; }

        public int InputReports { get; private set; }

        public Dictionary<(ushort Page, uint Usage), int> UsageCounts { get; } = [];

        public int Count(ushort page, uint usage) => UsageCounts.GetValueOrDefault((page, usage));

        public static HidSummary Parse(ReadOnlySpan<byte> descriptor)
        {
            var summary = new HidSummary();
            ushort usagePage = 0;
            var offset = 0;
            while (offset < descriptor.Length)
            {
                var prefix = descriptor[offset++];
                if (prefix == 0xFE)
                {
                    // Long item: bDataSize, bLongItemTag, data.
                    if (offset + 2 > descriptor.Length)
                    {
                        throw new InvalidOperationException("truncated long HID item");
                    }

                    offset += 2 + descriptor[offset];
                    continue;
                }

                var size = prefix & 0x03;
                if (size == 3)
                {
                    size = 4;
                }

                var type = (prefix >> 2) & 0x03;
                var tag = (prefix >> 4) & 0x0F;
                if (offset + size > descriptor.Length)
                {
                    throw new InvalidOperationException("truncated HID item");
                }

                uint value = 0;
                for (var i = 0; i < size; i++)
                {
                    value |= (uint)descriptor[offset + i] << (8 * i);
                }

                offset += size;
                switch (type)
                {
                    case 1: // Global
                        if (tag == 0)
                        {
                            usagePage = (ushort)value;
                        }
                        else if (tag == 8)
                        {
                            summary.ReportIds.Add((int)value);
                        }

                        break;
                    case 2: // Local
                        if (tag == 0)
                        {
                            summary.UsageCounts[(usagePage, value)] =
                                summary.Count(usagePage, value) + 1;
                        }

                        break;
                    case 0: // Main
                        if (tag == 8)
                        {
                            summary.InputReports++;
                        }
                        else if (tag is 9 or 11)
                        {
                            summary.FeatureOrOutputReports++;
                        }
                        else if (tag == 10)
                        {
                            if (value == 1)
                            {
                                summary.ApplicationCollections++;
                            }
                            else if (value == 2)
                            {
                                summary.LogicalCollections++;
                            }
                        }

                        break;
                }
            }

            return summary;
        }
    }
}
