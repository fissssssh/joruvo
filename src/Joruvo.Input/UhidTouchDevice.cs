using System.Buffers.Binary;
using Joruvo.Core.Protocol;

namespace Joruvo.Input;

/// <summary>
/// Sends the three UHID control messages used by <see cref="UhidTouchDevice"/>. The live
/// implementation forwards to a <see cref="Core.Session.ControlChannel"/>; tests record the calls
/// instead of opening a socket.
/// </summary>
public interface IUhidTransport
{
    void Create(ushort id, ushort vendorId, ushort productId, string name, ReadOnlySpan<byte> descriptor);

    void SendInput(ushort id, ReadOnlySpan<byte> data, bool droppable);

    void Destroy(ushort id);
}

/// <summary>
/// Virtual 10-contact touch screen injected through scrcpy's UHID control messages.
///
/// The report descriptor follows the Windows 7 style: one Digitizer/Touch Screen application
/// collection with report id 1 and ten logical collections, each containing a contact identifier,
/// a tip switch plus padding, and an X/Y pair. Every report contains all ten contacts (61 bytes),
/// so a dropped report cannot leave a stale contact behind.
///
/// The descriptor deliberately has no feature or output report and in particular no Contact Count
/// Maximum (usage 0x55): scrcpy-server only forwards UHID_OUTPUT and never answers GET_REPORT, and
/// a feature report would make the kernel hid-multitouch driver wait for a reply during probe.
/// The Contact Identifier usage is what makes hid-multitouch claim the device, with its default of
/// ten contacts.
///
/// The class is not thread-safe: input is serialized on the UI thread.
/// </summary>
public sealed class UhidTouchDevice
{
    /// <summary>UHID device id used on the control channel.</summary>
    public const ushort DeviceId = 1;

    /// <summary>Placeholder vendor id of the 0x1209 pid.codes range (not a real vendor).</summary>
    public const ushort VendorId = 0x1209;

    /// <summary>Placeholder product id (not a real product).</summary>
    public const ushort ProductId = 0x0001;

    public const string DeviceName = "Joruvo Touch";

    public const byte ReportId = 1;

    public const int MaxContacts = 10;

    /// <summary>Contact id (1 byte), tip switch plus padding (1 byte), X and Y (2 bytes each).</summary>
    public const int ContactReportSize = 6;

    /// <summary>Report id plus ten full contact records.</summary>
    public const int ReportSize = 1 + (MaxContacts * ContactReportSize);

    /// <summary>Logical maximum of the X/Y fields.</summary>
    public const int CoordinateMaximum = 32767;

    private static readonly byte[] DescriptorBytes = BuildDescriptor();

    private readonly IUhidTransport _transport;
    private readonly Dictionary<long, int> _pointerContacts = [];
    private readonly long?[] _slotPointers = new long?[MaxContacts];
    private readonly bool[] _tip = new bool[MaxContacts];
    private readonly ushort[] _x = new ushort[MaxContacts];
    private readonly ushort[] _y = new ushort[MaxContacts];

    private bool _created;
    private int _rotationDegrees;
    private int _pressJitter;

    public UhidTouchDevice(IUhidTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    /// <summary>
    /// The HID report descriptor sent with UHID_CREATE. It is static: the same descriptor is valid
    /// for every device instance.
    /// </summary>
    public static ReadOnlySpan<byte> Descriptor => DescriptorBytes;

    /// <summary>True between a successful <see cref="Create"/> and <see cref="Destroy"/>.</summary>
    public bool IsCreated => _created;

    /// <summary>Display rotation in degrees (Surface.ROTATION_* mapped to 0, 90, 180 or 270).</summary>
    public int RotationDegrees => _rotationDegrees;

    /// <summary>
    /// Creates the device on the server. Returns false when it already exists, so repeated calls
    /// cannot send a second UHID_CREATE. The call is never dropped by the control channel.
    /// </summary>
    public bool Create()
    {
        if (_created)
        {
            return false;
        }

        ResetState();
        _transport.Create(DeviceId, VendorId, ProductId, DeviceName, DescriptorBytes);
        _created = true;
        return true;
    }

    /// <summary>
    /// Destroys the device on the server. Returns false when it was not created. The call is never
    /// dropped by the control channel.
    /// </summary>
    public bool Destroy()
    {
        if (!_created)
        {
            ResetState();
            return false;
        }

        _transport.Destroy(DeviceId);
        _created = false;
        ResetState();
        return true;
    }

    /// <summary>
    /// Lifts every finger with one full report (used when focus is lost or the session is about to
    /// go away). Returns false when no contact was pressed.
    /// </summary>
    public bool ReleaseAll()
    {
        var hadContacts = _pointerContacts.Count > 0;
        ResetState();
        if (_created && hadContacts)
        {
            SendReport(droppable: false);
        }

        return hadContacts;
    }

    /// <summary>
    /// Sets the current display rotation. Coordinates received by <see cref="Touch"/> are frame
    /// coordinates in the rotated display; they are rotated back into the natural device
    /// orientation before they are scaled. 90 and 270 swap the natural width and height.
    /// </summary>
    public void SetDisplayRotation(int rotationDegrees)
    {
        if (rotationDegrees is not (0 or 90 or 180 or 270))
        {
            throw new ArgumentOutOfRangeException(
                nameof(rotationDegrees),
                rotationDegrees,
                "The display rotation must be 0, 90, 180 or 270 degrees.");
        }

        _rotationDegrees = rotationDegrees;
    }

    /// <summary>
    /// Injects one touch event. Only DOWN/MOVE/UP (and the pointer/cancel variants) change state;
    /// other motion actions are ignored. Returns true when a full report was sent.
    /// </summary>
    /// <param name="action">Motion action from the input layer.</param>
    /// <param name="pointerId">Keymap pointer 0..9 (same contact id) or a negative mouse pointer.</param>
    /// <param name="x">X in current video frame coordinates.</param>
    /// <param name="y">Y in current video frame coordinates.</param>
    /// <param name="frameWidth">Current video frame width.</param>
    /// <param name="frameHeight">Current video frame height.</param>
    /// <param name="droppable">MOVE reports may be dropped by a backed-up control queue; UP never is.</param>
    public bool Touch(
        MotionAction action,
        long pointerId,
        int x,
        int y,
        int frameWidth,
        int frameHeight,
        bool droppable)
    {
        if (!_created)
        {
            return false;
        }

        var hasFrame = frameWidth > 0 && frameHeight > 0;
        return action switch
        {
            MotionAction.Down or MotionAction.PointerDown when hasFrame =>
                Press(pointerId, x, y, frameWidth, frameHeight),
            MotionAction.Move when hasFrame =>
                Move(pointerId, x, y, frameWidth, frameHeight, droppable),
            MotionAction.Up or MotionAction.PointerUp or MotionAction.Cancel =>
                Release(pointerId, x, y, hasFrame ? frameWidth : 0, hasFrame ? frameHeight : 0),
            _ => false,
        };
    }

    private bool Press(long pointerId, int x, int y, int frameWidth, int frameHeight)
    {
        if (_pointerContacts.ContainsKey(pointerId))
        {
            return false;
        }

        var contact = -1;
        if (pointerId >= 0 && pointerId < MaxContacts && _slotPointers[pointerId] is null)
        {
            // Keymap pointers map directly onto their contact id while it is free.
            contact = (int)pointerId;
        }
        else
        {
            // Negative mouse pointers take the lowest free contact. A keymap pointer whose own
            // contact was taken by the mouse also falls back to a free slot instead of dropping.
            for (var slot = 0; slot < MaxContacts; slot++)
            {
                if (_slotPointers[slot] is null)
                {
                    contact = slot;
                    break;
                }
            }

            if (contact < 0)
            {
                return false;
            }
        }

        var (naturalWidth, naturalHeight, naturalX, naturalY) =
            ToNatural(x, y, frameWidth, frameHeight);
        var scaledX = Scale(naturalX, naturalWidth);
        var scaledY = Scale(naturalY, naturalHeight);

        // hid-multitouch may suppress an unchanged ABS_MT_POSITION. Alternate a one-unit nudge
        // between consecutive DOWNs so that pressing the same spot twice is still a new contact.
        if (_pressJitter != 0)
        {
            scaledX = Math.Min(CoordinateMaximum, scaledX + _pressJitter);
            scaledY = Math.Min(CoordinateMaximum, scaledY + _pressJitter);
        }

        _pressJitter ^= 1;

        _pointerContacts[pointerId] = contact;
        _slotPointers[contact] = pointerId;
        _tip[contact] = true;
        _x[contact] = (ushort)scaledX;
        _y[contact] = (ushort)scaledY;
        SendReport(droppable: false);
        return true;
    }

    private bool Move(long pointerId, int x, int y, int frameWidth, int frameHeight, bool droppable)
    {
        if (!_pointerContacts.TryGetValue(pointerId, out var contact))
        {
            return false;
        }

        UpdateCoordinate(contact, x, y, frameWidth, frameHeight);
        SendReport(droppable);
        return true;
    }

    private bool Release(long pointerId, int x, int y, int frameWidth, int frameHeight)
    {
        if (!_pointerContacts.Remove(pointerId, out var contact))
        {
            return false;
        }

        _slotPointers[contact] = null;
        _tip[contact] = false;
        if (frameWidth > 0 && frameHeight > 0)
        {
            UpdateCoordinate(contact, x, y, frameWidth, frameHeight);
        }

        SendReport(droppable: false);
        return true;
    }

    private void UpdateCoordinate(int contact, int x, int y, int frameWidth, int frameHeight)
    {
        var (naturalWidth, naturalHeight, naturalX, naturalY) =
            ToNatural(x, y, frameWidth, frameHeight);
        _x[contact] = (ushort)Scale(naturalX, naturalWidth);
        _y[contact] = (ushort)Scale(naturalY, naturalHeight);
    }

    /// <summary>
    /// Maps a point in the current (rotated) video frame back to natural device coordinates.
    /// The angle uses Android's display-rotation convention (ROTATION_90, ROTATION_180,
    /// ROTATION_270). The input reader rotates natural coordinates by the display rotation, so
    /// this inverse has to rotate in the opposite direction. The 90/270 directions were verified
    /// against Android 16 on a physical device.
    /// </summary>
    private (int Width, int Height, int X, int Y) ToNatural(
        int x,
        int y,
        int frameWidth,
        int frameHeight)
    {
        x = Math.Clamp(x, 0, frameWidth - 1);
        y = Math.Clamp(y, 0, frameHeight - 1);
        return _rotationDegrees switch
        {
            90 => (frameHeight, frameWidth, frameHeight - 1 - y, x),
            180 => (frameWidth, frameHeight, frameWidth - 1 - x, frameHeight - 1 - y),
            270 => (frameHeight, frameWidth, y, frameWidth - 1 - x),
            _ => (frameWidth, frameHeight, x, y),
        };
    }

    private static int Scale(int value, int extent)
    {
        if (extent <= 1)
        {
            return 0;
        }

        return (int)((long)value * CoordinateMaximum / (extent - 1));
    }

    private void SendReport(bool droppable)
    {
        var report = new byte[ReportSize];
        report[0] = ReportId;
        for (var contact = 0; contact < MaxContacts; contact++)
        {
            var offset = 1 + (contact * ContactReportSize);
            report[offset] = (byte)contact;
            report[offset + 1] = (byte)(_tip[contact] ? 1 : 0);
            BinaryPrimitives.WriteUInt16LittleEndian(report.AsSpan(offset + 2), _x[contact]);
            BinaryPrimitives.WriteUInt16LittleEndian(report.AsSpan(offset + 4), _y[contact]);
        }

        _transport.SendInput(DeviceId, report, droppable);
    }

    private void ResetState()
    {
        _pointerContacts.Clear();
        Array.Clear(_slotPointers);
        Array.Clear(_tip);
        Array.Clear(_x);
        Array.Clear(_y);
        _pressJitter = 0;
    }

    /// <summary>
    /// Builds the Win7-style descriptor: ten logical collections, each with its own contact id,
    /// tip switch, seven padding bits, X and Y. Usage page switches are required because contact
    /// id/tip live on the Digitizer page while X/Y are Generic Desktop usages.
    /// </summary>
    private static byte[] BuildDescriptor()
    {
        var descriptor = new List<byte>(640)
        {
            0x05, 0x0D, // Usage Page (Digitizer)
            0x09, 0x04, // Usage (Touch Screen)
            0xA1, 0x01, // Collection (Application)
            0x85, 0x01, //   Report ID (1)
        };

        for (var contact = 0; contact < MaxContacts; contact++)
        {
            descriptor.AddRange(
            [
                0xA1, 0x02,       //   Collection (Logical)
                0x05, 0x0D,       //     Usage Page (Digitizer)
                0x09, 0x51,       //     Usage (Contact Identifier)
                0x15, 0x00,       //     Logical Minimum (0)
                0x25, 0x09,       //     Logical Maximum (9)
                0x75, 0x08,       //     Report Size (8)
                0x95, 0x01,       //     Report Count (1)
                0x81, 0x02,       //     Input (Data,Var,Abs)
                0x09, 0x42,       //     Usage (Tip Switch)
                0x15, 0x00,       //     Logical Minimum (0)
                0x25, 0x01,       //     Logical Maximum (1)
                0x75, 0x01,       //     Report Size (1)
                0x95, 0x01,       //     Report Count (1)
                0x81, 0x02,       //     Input (Data,Var,Abs)
                0x95, 0x07,       //     Report Count (7)
                0x81, 0x03,       //     Input (Const,Var,Abs) - padding to one byte
                0x05, 0x01,       //     Usage Page (Generic Desktop)
                0x09, 0x30,       //     Usage (X)
                0x15, 0x00,       //     Logical Minimum (0)
                0x26, 0xFF, 0x7F, //     Logical Maximum (32767)
                0x75, 0x10,       //     Report Size (16)
                0x95, 0x01,       //     Report Count (1)
                0x81, 0x02,       //     Input (Data,Var,Abs)
                0x09, 0x31,       //     Usage (Y)
                0x15, 0x00,       //     Logical Minimum (0)
                0x26, 0xFF, 0x7F, //     Logical Maximum (32767)
                0x75, 0x10,       //     Report Size (16)
                0x95, 0x01,       //     Report Count (1)
                0x81, 0x02,       //     Input (Data,Var,Abs)
                0xC0,             //   End Collection
            ]);
        }

        descriptor.Add(0xC0); // End Collection (Application)
        return [.. descriptor];
    }
}
