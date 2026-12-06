using Joruvo.Core.Protocol;

namespace Joruvo.Input;

/// <summary>Minimal clipboard transport so the synchronization logic stays testable.</summary>
public interface IClipboardSink
{
    void SetClipboard(ulong sequence, bool paste, string text);
}

/// <summary>
/// Host ↔ device clipboard bookkeeping:
/// <list type="bullet">
/// <item>device text is de-duplicated and never echoed back to the device;</item>
/// <item>host text is only sent when it differs from the last device text (no feedback loop);</item>
/// <item>paste requests use a monotonically increasing sequence and are resent once when the
/// server acknowledgement is missing.</item>
/// </list>
/// </summary>
public sealed class ClipboardSynchronizer
{
    public const int DefaultAckTimeoutMs = 1000;
    public const int MaxRetries = 1;

    private readonly IClipboardSink _sink;
    private readonly Action<string>? _log;
    private readonly Func<long> _clock;

    private PendingClipboard? _pending;
    private string? _lastDeviceText;
    private string? _lastSentText;
    private ulong _nextSequence = 1;

    public ClipboardSynchronizer(IClipboardSink sink, Action<string>? log = null, Func<long>? clock = null)
    {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
        _log = log;
        _clock = clock ?? (() => Environment.TickCount64);
    }

    /// <summary>When false no message is sent and device text is not reported.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Sequence that will be used by the next paste request (0 is the protocol's invalid value).</summary>
    public ulong NextSequence => _nextSequence;

    public bool HasPendingAcknowledgement => _pending is not null;

    public string? LastDeviceText => _lastDeviceText;

    public string? LastSentText => _lastSentText;

    /// <summary>
    /// Sends host clipboard text to the device. Set <paramref name="paste"/> to also press PASTE on
    /// the device (the only case that needs an acknowledgement). <paramref name="force"/> bypasses
    /// the de-duplication, for explicit "send text" actions. Returns false when nothing was sent.
    /// </summary>
    public bool SendFromHost(string? text, bool paste = false, bool force = false)
    {
        if (string.IsNullOrEmpty(text) || (!Enabled && !force))
        {
            return false;
        }

        text = Utf8Text.TruncateString(text, ScrcpyProtocol.MaxClipboardTextLength);
        if (text.Length == 0)
        {
            return false;
        }

        // The device produced this text; echoing it back would reset its clipboard and the cursor.
        if (!force && string.Equals(text, _lastDeviceText, StringComparison.Ordinal))
        {
            return false;
        }

        if (!force && !paste && string.Equals(text, _lastSentText, StringComparison.Ordinal))
        {
            return false;
        }

        var sequence = paste ? _nextSequence : ScrcpyProtocol.SequenceInvalid;
        _sink.SetClipboard(sequence, paste, text);
        _lastSentText = text;

        if (sequence != ScrcpyProtocol.SequenceInvalid)
        {
            _pending = new PendingClipboard(sequence, paste, text, _clock(), 0);
            _nextSequence++;
        }

        return true;
    }

    /// <summary>
    /// Handles a clipboard message from the device. Returns true when the host clipboard should be
    /// updated with <paramref name="text"/> (repeats and our own text are filtered out).
    /// </summary>
    public bool ReceiveFromDevice(string? text)
    {
        if (!Enabled || string.IsNullOrEmpty(text))
        {
            return false;
        }

        text = Utf8Text.TruncateString(text, ScrcpyProtocol.MaxClipboardTextLength);
        if (string.Equals(text, _lastDeviceText, StringComparison.Ordinal))
        {
            return false;
        }

        _lastDeviceText = text;

        // A device echo of text we pushed (or are about to paste) is not a new clipboard.
        if (string.Equals(text, _lastSentText, StringComparison.Ordinal))
        {
            return false;
        }

        // The device clipboard has moved away from our last push; allow sending that text again.
        _lastSentText = null;

        if (_pending is { } pendingText && string.Equals(text, pendingText.Text, StringComparison.Ordinal))
        {
            return false;
        }

        return true;
    }

    public void Acknowledge(ulong sequence)
    {
        if (_pending is { } pending && pending.Sequence == sequence)
        {
            _pending = null;
        }
    }

    /// <summary>Call periodically (e.g. once per second) to resend unacknowledged paste requests.</summary>
    public void Tick()
    {
        if (_pending is not { } pending)
        {
            return;
        }

        var elapsed = _clock() - pending.SentAtMs;
        if (elapsed < DefaultAckTimeoutMs)
        {
            return;
        }

        if (pending.Retries < MaxRetries)
        {
            _pending = pending with { SentAtMs = _clock(), Retries = pending.Retries + 1 };
            _sink.SetClipboard(pending.Sequence, pending.Paste, pending.Text);
            _log?.Invoke($"clipboard: no acknowledgement for sequence {pending.Sequence}, resent once");
            return;
        }

        _pending = null;
        _log?.Invoke($"clipboard: sequence {pending.Sequence} was never acknowledged (device may not support it)");
    }

    public void Reset()
    {
        _pending = null;
        _lastDeviceText = null;
        _lastSentText = null;
        _nextSequence = 1;
    }

    private readonly record struct PendingClipboard(
        ulong Sequence,
        bool Paste,
        string Text,
        long SentAtMs,
        int Retries);
}
