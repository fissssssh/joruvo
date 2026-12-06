using System.Buffers.Binary;
using System.Text;

namespace Joruvo.Core.Protocol;

public enum DeviceMessageType : byte
{
    Clipboard = 0,
    AckClipboard = 1,
    UhidOutput = 2,
}

public abstract record DeviceMessage;

public sealed record ClipboardMessage(string Text) : DeviceMessage;

public sealed record ClipboardAckMessage(ulong Sequence) : DeviceMessage;

public sealed record UhidOutputMessage(ushort Id, byte[] Data) : DeviceMessage;

/// <summary>Reads device-to-client messages from the control socket.</summary>
public static class DeviceMessageReader
{
    private const int MaxClipboardBytes = ScrcpyProtocol.MaxControlMessageSize - 5;

    public static async ValueTask<DeviceMessage?> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var typeBuffer = new byte[1];
        if (!await StreamUtil.ReadExactOrEofAsync(stream, typeBuffer, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        switch ((DeviceMessageType)typeBuffer[0])
        {
            case DeviceMessageType.Clipboard:
            {
                var lengthBuffer = new byte[4];
                await StreamUtil.ReadExactAsync(stream, lengthBuffer, cancellationToken).ConfigureAwait(false);
                var length = BinaryPrimitives.ReadInt32BigEndian(lengthBuffer);
                if (length is < 0 or > MaxClipboardBytes)
                {
                    throw new ScrcpyProtocolException($"Invalid clipboard length {length}.");
                }

                var payload = new byte[length];
                await StreamUtil.ReadExactAsync(stream, payload, cancellationToken).ConfigureAwait(false);
                return new ClipboardMessage(Encoding.UTF8.GetString(payload));
            }

            case DeviceMessageType.AckClipboard:
            {
                var buffer = new byte[8];
                await StreamUtil.ReadExactAsync(stream, buffer, cancellationToken).ConfigureAwait(false);
                return new ClipboardAckMessage(BinaryPrimitives.ReadUInt64BigEndian(buffer));
            }

            case DeviceMessageType.UhidOutput:
            {
                var header = new byte[4];
                await StreamUtil.ReadExactAsync(stream, header, cancellationToken).ConfigureAwait(false);
                var id = BinaryPrimitives.ReadUInt16BigEndian(header);
                var length = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2));
                var payload = new byte[length];
                await StreamUtil.ReadExactAsync(stream, payload, cancellationToken).ConfigureAwait(false);
                return new UhidOutputMessage(id, payload);
            }

            default:
                throw new ScrcpyProtocolException($"Unknown device message type {typeBuffer[0]}.");
        }
    }
}
