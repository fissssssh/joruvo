using System.Buffers.Binary;
using System.IO;
using Joruvo.Core.Protocol;
using Joruvo.Media;

namespace Joruvo.Media.Tests;

/// <summary>
/// Playback-logic tests using scrcpy's <c>raw</c> audio codec (s16le passthrough), so they need
/// neither FFmpeg nor a sound card.
/// </summary>
public sealed class AudioPlayerTests
{
    [Fact]
    public async Task LargePackets_TrimQueuedAudioToTarget()
    {
        const int packetCount = 8;
        const int packetBytes = 100 * AudioStatistics.BytesPerMillisecond;
        var reader = new AudioStreamReader(BuildRawStream(packetCount, packetBytes));
        await reader.ReadCodecAsync();
        var sink = new FakeAudioSink();
        var player = new AudioPlayer(
            reader,
            new AudioPlayerOptions { BufferTargetMs = 100 },
            (_, _) => sink);

        player.Start();
        await WaitForAsync(() => player.Statistics.Snapshot().Packets == packetCount, TimeSpan.FromSeconds(5));
        await player.DisposeAsync();

        var snapshot = player.Statistics.Snapshot();
        Assert.True(snapshot.DroppedMs >= 200, $"expected buffer trimming, dropped {snapshot.DroppedMs} ms");
        Assert.True(sink.Started);
    }

    [Fact]
    public async Task RawStream_PlaysThroughSink_AndCountsPackets()
    {
        const int packetCount = 30;
        const int packetBytes = 20 * AudioStatistics.BytesPerMillisecond;
        var stream = BuildRawStream(packetCount, packetBytes);
        var reader = new AudioStreamReader(stream);
        await reader.ReadCodecAsync();
        var sink = new FakeAudioSink();
        var player = new AudioPlayer(
            reader,
            new AudioPlayerOptions { BufferTargetMs = 100 },
            (_, _) => sink);

        player.Start();
        await WaitForAsync(() => player.Statistics.Snapshot().Packets == packetCount, TimeSpan.FromSeconds(5));
        await player.DisposeAsync();

        var snapshot = player.Statistics.Snapshot();
        Assert.Equal(packetCount, snapshot.Packets);
        Assert.Equal(packetCount, snapshot.DecodedFrames);
        Assert.Equal(0, snapshot.DecodeErrors);
        Assert.True(sink.Started, "the sink must start once the target buffer is filled");
        Assert.True(sink.ReceivedBytes > 0);
        Assert.True(snapshot.PcmBytes > 0);
    }

    [Fact]
    public async Task VolumeAndMute_ScaleOrSilencePcm()
    {
        const int packetCount = 4;
        const int packetBytes = 20 * AudioStatistics.BytesPerMillisecond;
        const short sample = 10_000;
        var packet = BuildPcmPacket(sample, packetBytes / sizeof(short));

        var halfSink = new FakeAudioSink();
        var halfReader = new AudioStreamReader(BuildRawStream(packet, packetCount));
        await halfReader.ReadCodecAsync();
        var halfPlayer = new AudioPlayer(
            halfReader,
            new AudioPlayerOptions { BufferTargetMs = 500, VolumePercent = 50 },
            (_, _) => halfSink);
        halfPlayer.Start();
        await WaitForAsync(() => halfPlayer.Statistics.Snapshot().Packets == packetCount, TimeSpan.FromSeconds(5));
        await halfPlayer.DisposeAsync();

        var halfSamples = halfSink.ReadAllSamples();
        Assert.NotEmpty(halfSamples);
        Assert.All(halfSamples, value => Assert.Equal(sample / 2, value));

        var mutedSink = new FakeAudioSink();
        var mutedReader = new AudioStreamReader(BuildRawStream(packet, packetCount));
        await mutedReader.ReadCodecAsync();
        var mutedPlayer = new AudioPlayer(
            mutedReader,
            new AudioPlayerOptions { BufferTargetMs = 500, Muted = true },
            (_, _) => mutedSink);
        mutedPlayer.Start();
        await WaitForAsync(() => mutedPlayer.Statistics.Snapshot().Packets == packetCount, TimeSpan.FromSeconds(5));
        await mutedPlayer.DisposeAsync();

        Assert.All(mutedSink.ReadAllSamples(), value => Assert.Equal(0, value));
    }

    [Fact]
    public async Task MissingOutputDevice_KeepsDrainingAndReportsError()
    {
        const int packetCount = 6;
        var reader = new AudioStreamReader(BuildRawStream(packetCount, 20 * AudioStatistics.BytesPerMillisecond));
        await reader.ReadCodecAsync();
        var player = new AudioPlayer(
            reader,
            new AudioPlayerOptions { BufferTargetMs = 100 },
            (_, _) => throw new InvalidOperationException("no audio endpoint"));

        player.Start();
        await WaitForAsync(() => player.Statistics.Snapshot().Packets == packetCount, TimeSpan.FromSeconds(5));
        await player.DisposeAsync();

        var snapshot = player.Statistics.Snapshot();
        Assert.Equal(packetCount, snapshot.Packets);
        Assert.False(snapshot.OutputAvailable);
        Assert.NotNull(snapshot.OutputError);
        Assert.Equal(snapshot.PcmBytes, (long)Math.Round(snapshot.DroppedMs * AudioStatistics.BytesPerMillisecond));
    }

    private static byte[] BuildPcmPacket(short sample, int samples)
    {
        var bytes = new byte[samples * sizeof(short)];
        for (var i = 0; i < samples; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), sample);
        }

        return bytes;
    }

    private static MemoryStream BuildRawStream(int packetCount, int packetBytes)
    {
        var payload = new byte[packetBytes];
        var packets = Enumerable.Repeat(payload, packetCount).ToArray();
        return BuildRawStream(packets, packetCount);
    }

    private static MemoryStream BuildRawStream(byte[] payload, int packetCount)
    {
        return BuildRawStream(Enumerable.Repeat(payload, packetCount).ToArray(), packetCount);
    }

    private static MemoryStream BuildRawStream(byte[][] packets, int packetCount)
    {
        var stream = new MemoryStream();
        var codec = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(codec, 0x00726177); // "raw"
        stream.Write(codec);

        var pts = 0L;
        for (var i = 0; i < packetCount; i++)
        {
            var header = new byte[PacketHeader.Length];
            BinaryPrimitives.WriteUInt64BigEndian(header, (ulong)pts);
            BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8), packets[i].Length);
            stream.Write(header);
            stream.Write(packets[i]);
            pts += 20_000;
        }

        stream.Position = 0;
        return stream;
    }

    private static async Task WaitForAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.Fail("Timed out waiting for audio packets.");
    }

    private sealed class FakeAudioSink : IAudioSink
    {
        private readonly MemoryStream _data = new();
        private long _queuedBytes;

        public bool IsAvailable => true;

        public string? FailureReason => null;

        public string? Description => "fake";

        public int SampleRate => AudioStatistics.SampleRate;

        public int Channels => AudioStatistics.Channels;

        public TimeSpan BufferedDuration =>
            TimeSpan.FromMilliseconds(_queuedBytes / (double)AudioStatistics.BytesPerMillisecond);

        public bool Started { get; private set; }

        public long ReceivedBytes => _data.Length;

        public event Action<Exception>? Faulted
        {
            add { }
            remove { }
        }

        public void Start() => Started = true;

        public void Write(byte[] buffer, int count)
        {
            _data.Write(buffer, 0, count);
            _queuedBytes += count;
        }

        public void DiscardOldest(int bytes)
        {
            var remaining = (int)Math.Min(bytes, _queuedBytes);
            _queuedBytes -= remaining;
        }

        public short[] ReadAllSamples()
        {
            var bytes = _data.ToArray();
            var samples = new short[bytes.Length / sizeof(short)];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i * 2));
            }

            return samples;
        }

        public void Dispose()
        {
        }
    }
}
