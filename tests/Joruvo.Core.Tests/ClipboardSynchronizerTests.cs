using Joruvo.Core.Protocol;
using Joruvo.Input;

namespace Joruvo.Core.Tests;

public sealed class ClipboardSynchronizerTests
{
    private sealed class FakeClock
    {
        public long Now { get; set; } = 1_000;

        public long Read() => Now;
    }

    private static ClipboardSynchronizer Create(out RecordingInputSink sink, out FakeClock clock, out List<string> log)
    {
        sink = new RecordingInputSink();
        clock = new FakeClock();
        var messages = new List<string>();
        log = messages;
        return new ClipboardSynchronizer(sink, messages.Add, clock.Read);
    }

    [Fact]
    public void Autosync_UsesInvalidSequenceAndDeduplicates()
    {
        var sync = Create(out var sink, out _, out _);

        Assert.True(sync.SendFromHost("hello"));
        Assert.False(sync.SendFromHost("hello"));

        var clipboard = Assert.Single(sink.Clipboards);
        Assert.Equal(ScrcpyProtocol.SequenceInvalid, clipboard.Sequence);
        Assert.False(clipboard.Paste);
        Assert.Equal("hello", clipboard.Text);
    }

    [Fact]
    public void Paste_UsesMonotonicSequenceAndRequestsAck()
    {
        var sync = Create(out var sink, out _, out _);

        Assert.True(sync.SendFromHost("first", paste: true));
        Assert.True(sync.SendFromHost("second", paste: true));

        Assert.Equal(2, sink.Clipboards.Count);
        Assert.Equal(1UL, sink.Clipboards[0].Sequence);
        Assert.Equal(2UL, sink.Clipboards[1].Sequence);
        Assert.True(sink.Clipboards[0].Paste);
        Assert.Equal(3UL, sync.NextSequence);
        Assert.True(sync.HasPendingAcknowledgement);
    }

    [Fact]
    public void Ack_ClearsThePendingRequest()
    {
        var sync = Create(out _, out var clock, out _);

        sync.SendFromHost("text", paste: true);
        sync.Acknowledge(1);
        Assert.False(sync.HasPendingAcknowledgement);

        clock.Now += 5_000;
        sync.Tick();
        Assert.False(sync.HasPendingAcknowledgement);
    }

    [Fact]
    public void MissingAck_IsResentOnceThenAbandoned()
    {
        var sync = Create(out var sink, out var clock, out var log);

        sync.SendFromHost("text", paste: true);
        clock.Now += 999;
        sync.Tick();
        Assert.Single(sink.Clipboards);

        clock.Now += 1;
        sync.Tick();
        Assert.Equal(2, sink.Clipboards.Count);
        Assert.Equal(1UL, sink.Clipboards[1].Sequence);
        Assert.Contains(log, line => line.Contains("resent once", StringComparison.Ordinal));

        clock.Now += 5_000;
        sync.Tick();
        Assert.Equal(2, sink.Clipboards.Count);
        Assert.False(sync.HasPendingAcknowledgement);
        Assert.Contains(log, line => line.Contains("never acknowledged", StringComparison.Ordinal));
    }

    [Fact]
    public void DeviceText_IsNotEchoedBack()
    {
        var sync = Create(out var sink, out _, out _);

        Assert.True(sync.ReceiveFromDevice("from device"));
        Assert.False(sync.ReceiveFromDevice("from device"));
        Assert.False(sync.SendFromHost("from device"));

        Assert.Empty(sink.Clipboards);
    }

    [Fact]
    public void HostTextEchoedByTheDevice_IsIgnored()
    {
        var sync = Create(out _, out _, out _);

        sync.SendFromHost("host text");
        Assert.False(sync.ReceiveFromDevice("host text"));
        Assert.True(sync.ReceiveFromDevice("other text"));
    }

    [Fact]
    public void DeviceTextChanging_AwayAllowsResendingThePreviousHostText()
    {
        var sync = Create(out _, out _, out _);

        Assert.True(sync.SendFromHost("A"));
        Assert.False(sync.SendFromHost("A"));
        Assert.True(sync.ReceiveFromDevice("B"));
        Assert.True(sync.SendFromHost("A"));
    }

    [Fact]
    public void LongText_IsTruncatedToTheProtocolLimit()
    {
        var sync = Create(out var sink, out _, out _);
        var text = new string('x', ScrcpyProtocol.MaxClipboardTextLength + 100);

        Assert.True(sync.SendFromHost(text));
        Assert.Equal(ScrcpyProtocol.MaxClipboardTextLength, sink.Clipboards[0].Text.Length);
    }

    [Fact]
    public void Disabled_DoesNothing()
    {
        var sync = Create(out var sink, out _, out _);
        sync.Enabled = false;

        Assert.False(sync.SendFromHost("hello"));
        Assert.False(sync.ReceiveFromDevice("hello"));
        Assert.Empty(sink.Clipboards);
    }

    [Fact]
    public void ExplicitSend_BypassesDisableAndDedupe()
    {
        var sync = Create(out var sink, out _, out _);
        sync.SendFromHost("hello");
        sync.Enabled = false;

        Assert.True(sync.SendFromHost("hello", paste: true, force: true));
        Assert.Equal(2, sink.Clipboards.Count);
        Assert.True(sink.Clipboards[^1].Paste);
    }

    [Fact]
    public void Reset_ClearsSequenceAndDedupeState()
    {
        var sync = Create(out var sink, out _, out _);

        sync.SendFromHost("text", paste: true);
        sync.Reset();

        Assert.Equal(1UL, sync.NextSequence);
        Assert.True(sync.SendFromHost("text", paste: true));
        Assert.Equal(1UL, sink.Clipboards[^1].Sequence);
    }
}
