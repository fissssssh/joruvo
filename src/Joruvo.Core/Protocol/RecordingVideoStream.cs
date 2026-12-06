namespace Joruvo.Core.Protocol;

/// <summary>
/// Read-through wrapper that mirrors every byte read from the video socket into a recording
/// stream. The wrapper keeps the raw scrcpy stream (codec id, session and media packets) intact,
/// so a recording can be replayed by <see cref="VideoStreamReader"/> without conversion.
/// </summary>
public sealed class RecordingVideoStream : Stream
{
    private readonly Stream _inner;
    private readonly Stream _recording;
    private readonly bool _leaveInnerOpen;
    private readonly bool _leaveRecordingOpen;
    private readonly object _writeGate = new();

    public RecordingVideoStream(Stream inner, Stream recording, bool leaveInnerOpen = false, bool leaveRecordingOpen = false)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _recording = recording ?? throw new ArgumentNullException(nameof(recording));
        _leaveInnerOpen = leaveInnerOpen;
        _leaveRecordingOpen = leaveRecordingOpen;
    }

    public long RecordedBytes { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = _inner.Read(buffer, offset, count);
        if (read > 0)
        {
            Mirror(buffer.AsSpan(offset, read));
        }

        return read;
    }

    public override int Read(Span<byte> buffer)
    {
        var read = _inner.Read(buffer);
        if (read > 0)
        {
            Mirror(buffer[..read]);
        }

        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await _inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        if (read > 0)
        {
            Mirror(buffer.Span[..read]);
        }

        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    private void Mirror(ReadOnlySpan<byte> data)
    {
        lock (_writeGate)
        {
            _recording.Write(data);
            RecordedBytes += data.Length;
        }
    }

    public override void Flush()
    {
        lock (_writeGate)
        {
            _recording.Flush();
        }
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            lock (_writeGate)
            {
                _recording.Flush();
                if (!_leaveRecordingOpen)
                {
                    _recording.Dispose();
                }
            }

            if (!_leaveInnerOpen)
            {
                _inner.Dispose();
            }
        }

        base.Dispose(disposing);
    }
}
