using System.Net.Sockets;
using System.Threading.Channels;
using Joruvo.Core.Protocol;

namespace Joruvo.Core.Session;

/// <summary>
/// Serializes control messages on a single writer and reads device messages on a dedicated
/// reader. The control socket is the only bidirectional scrcpy socket.
/// </summary>
public sealed class ControlChannel : IAsyncDisposable
{
    /// <summary>
    /// Soft queue limit. Above it only droppable messages (moves, scrolls) are discarded; presses,
    /// releases, keys and clipboard messages are always kept.
    /// </summary>
    public const int MaxPendingMessages = 256;

    /// <summary>Hard safety limit so a stuck socket cannot grow the queue without bound.</summary>
    public const int HardPendingLimit = 8192;

    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly Channel<byte[]> _queue;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _writerTask;
    private readonly Task _readerTask;
    private long _dropped;
    private long _queued;
    private long _pending;
    private string? _lastError;
    private int _faulted;
    private int _disposed;

    public ControlChannel(TcpClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _client.NoDelay = true;
        _stream = client.GetStream();
        _queue = Channel.CreateUnbounded<byte[]>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
            AllowSynchronousContinuations = false,
        });

        _writerTask = Task.Run(WriteLoopAsync);
        _readerTask = Task.Run(ReadLoopAsync);
    }

    public event Action<DeviceMessage>? DeviceMessageReceived;

    public event Action<Exception>? Faulted;

    public long DroppedMessages => Interlocked.Read(ref _dropped);

    public long QueuedMessages => Interlocked.Read(ref _queued);

    public string? LastError => Volatile.Read(ref _lastError);

    public int PendingMessages => (int)Interlocked.Read(ref _pending);

    public bool IsFaulted => Volatile.Read(ref _faulted) != 0;

    /// <summary>Enqueue a serialized message. Droppable messages are discarded if the queue backs up.</summary>
    public void Send(ReadOnlySpan<byte> message, bool droppable = false)
    {
        if (message.Length == 0 || IsFaulted)
        {
            return;
        }

        var pending = Interlocked.Read(ref _pending);
        if (pending >= HardPendingLimit || (droppable && pending >= MaxPendingMessages))
        {
            // Critical input (DOWN/UP/key/clipboard) is only dropped by the hard safety limit; a
            // queue this deep means the control socket is not draining at all.
            Interlocked.Increment(ref _dropped);
            return;
        }

        // Increment before publishing so the writer can never decrement below zero.
        Interlocked.Increment(ref _pending);
        if (!_queue.Writer.TryWrite(message.ToArray()))
        {
            Interlocked.Decrement(ref _pending);
            Interlocked.Increment(ref _dropped);
            return;
        }

        Interlocked.Increment(ref _queued);
    }

    public void Touch(
        MotionAction action,
        long pointerId,
        int x,
        int y,
        int screenWidth,
        int screenHeight,
        float pressure = 1f,
        MotionButton buttons = MotionButton.None,
        MotionButton actionButton = MotionButton.None,
        bool droppable = false)
    {
        Send(
            ControlMessageWriter.Touch(
                action,
                pointerId,
                x,
                y,
                screenWidth,
                screenHeight,
                pressure,
                buttons,
                actionButton),
            droppable);
    }

    public void TouchDown(long pointerId, int x, int y, int width, int height)
    {
        // Finger semantics: buttons/actionButton stay 0 (a real mouse would use Primary).
        Touch(MotionAction.Down, pointerId, x, y, width, height, 1f, MotionButton.None, MotionButton.None);
    }

    public void TouchMove(long pointerId, int x, int y, int width, int height)
    {
        Touch(MotionAction.Move, pointerId, x, y, width, height, 1f, MotionButton.None, MotionButton.None, droppable: true);
    }

    public void TouchUp(long pointerId, int x, int y, int width, int height)
    {
        Touch(MotionAction.Up, pointerId, x, y, width, height, 1f, MotionButton.None, MotionButton.None);
    }

    public void MouseDown(long pointerId, int x, int y, int width, int height)
    {
        Touch(MotionAction.Down, pointerId, x, y, width, height, 1f, MotionButton.Primary, MotionButton.Primary);
    }

    public void MouseMove(long pointerId, int x, int y, int width, int height)
    {
        Touch(MotionAction.Move, pointerId, x, y, width, height, 1f, MotionButton.Primary, MotionButton.None, droppable: true);
    }

    public void MouseUp(long pointerId, int x, int y, int width, int height)
    {
        Touch(MotionAction.Up, pointerId, x, y, width, height, 1f, MotionButton.None, MotionButton.Primary);
    }

    public void Key(
        KeyEventAction action,
        int keyCode,
        uint repeat = 0,
        MetaState metaState = MetaState.None)
    {
        Send(ControlMessageWriter.KeyCode(action, keyCode, repeat, metaState));
    }

    public void KeyTap(int keyCode, MetaState metaState = MetaState.None)
    {
        Key(KeyEventAction.Down, keyCode, 0, metaState);
        Key(KeyEventAction.Up, keyCode, 0, metaState);
    }

    public void Text(string text)
    {
        Send(ControlMessageWriter.Text(text));
    }

    public void Scroll(
        int x,
        int y,
        int width,
        int height,
        float horizontal,
        float vertical)
    {
        Send(ControlMessageWriter.Scroll(x, y, width, height, horizontal, vertical), droppable: true);
    }

    public void Back()
    {
        Send(ControlMessageWriter.BackOrScreenOn(KeyEventAction.Down));
        Send(ControlMessageWriter.BackOrScreenOn(KeyEventAction.Up));
    }

    /// <summary>Send one half of a BACK/SCREEN_ON event (the server may wake the screen instead).</summary>
    public void BackOrScreenOn(KeyEventAction action)
    {
        Send(ControlMessageWriter.BackOrScreenOn(action));
    }

    public void RotateDevice()
    {
        Send(ControlMessageWriter.RotateDevice());
    }

    public void SetDisplayPower(bool on)
    {
        Send(ControlMessageWriter.SetDisplayPower(on));
    }

    public void ResetVideo()
    {
        Send(ControlMessageWriter.ResetVideo());
    }

    public void StartApp(string name)
    {
        Send(ControlMessageWriter.StartApp(name));
    }

    public void SetClipboard(ulong sequence, bool paste, string text)
    {
        Send(ControlMessageWriter.SetClipboard(sequence, paste, text));
    }

    /// <summary>Create a virtual UHID device on the device. Never dropped.</summary>
    public void UhidCreate(
        ushort id,
        ushort vendorId,
        ushort productId,
        string name,
        ReadOnlySpan<byte> descriptor)
    {
        Send(ControlMessageWriter.UhidCreate(id, vendorId, productId, name, descriptor), droppable: false);
    }

    /// <summary>Send one UHID input report. Never dropped.</summary>
    public void UhidInput(ushort id, ReadOnlySpan<byte> data)
    {
        Send(ControlMessageWriter.UhidInput(id, data), droppable: false);
    }

    /// <summary>Destroy a virtual UHID device. Never dropped.</summary>
    public void UhidDestroy(ushort id)
    {
        Send(ControlMessageWriter.UhidDestroy(id), droppable: false);
    }

    /// <summary>Send a control message that carries no payload (panel/navigation commands).</summary>
    public void Command(ControlMessageType type)
    {
        Send(ControlMessageWriter.Command(type));
    }

    public void ExpandNotificationPanel() => Command(ControlMessageType.ExpandNotificationPanel);

    public void ExpandSettingsPanel() => Command(ControlMessageType.ExpandSettingsPanel);

    public void CollapsePanels() => Command(ControlMessageType.CollapsePanels);

    public void OpenHardKeyboardSettings() => Command(ControlMessageType.OpenHardKeyboardSettings);

    public void GetClipboard(CopyKey copyKey)
    {
        Send(ControlMessageWriter.GetClipboard(copyKey));
    }

    private async Task WriteLoopAsync()
    {
        try
        {
            await foreach (var message in _queue.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
            {
                try
                {
                    await _stream.WriteAsync(message, _cts.Token).ConfigureAwait(false);
                }
                finally
                {
                    Interlocked.Decrement(ref _pending);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            Fault(ex);
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                var message = await DeviceMessageReader.ReadAsync(_stream, _cts.Token).ConfigureAwait(false);
                if (message is null)
                {
                    throw new IOException("The device closed the control socket.");
                }

                DeviceMessageReceived?.Invoke(message);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        catch (Exception ex)
        {
            Fault(ex);
        }
    }

    private void Fault(Exception exception)
    {
        if (Interlocked.Exchange(ref _faulted, 1) == 0)
        {
            Volatile.Write(ref _lastError, exception.Message);
            try
            {
                _client.Close();
            }
            catch
            {
                // Best effort.
            }

            Faulted?.Invoke(exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        _queue.Writer.TryComplete();

        try
        {
            _client.Client.Shutdown(SocketShutdown.Both);
        }
        catch
        {
            // Best effort.
        }

        _client.Close();

        try
        {
            await Task.WhenAll(_writerTask, _readerTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch
        {
            // Best effort.
        }

        _client.Dispose();
        _cts.Dispose();
    }
}
