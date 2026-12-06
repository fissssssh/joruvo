using System.Buffers.Binary;
using System.Diagnostics;
using Joruvo.Core.Protocol;
using Joruvo.Media;

namespace Joruvo.Media.Tests;

public sealed class AudioStatisticsTests
{
    [Fact]
    public void OnPacketAndPcm_SnapshotReportsBitrateAndBuffer()
    {
        var statistics = new AudioStatistics();
        statistics.OnPacket(4000);
        statistics.OnPacket(4000);
        statistics.OnPcm(AudioStatistics.BytesPerMillisecond * 100);
        statistics.OnDropped(AudioStatistics.BytesPerMillisecond * 10);
        statistics.OnSilence(AudioStatistics.BytesPerMillisecond * 5);
        statistics.SetBuffer(92.4, 100);

        var snapshot = statistics.Snapshot();

        Assert.Equal(2, snapshot.Packets);
        Assert.Equal(8000, snapshot.Bytes);
        Assert.Equal(AudioStatistics.BytesPerMillisecond * 100, snapshot.PcmBytes);
        Assert.Equal(92, snapshot.BufferMs);
        Assert.Equal(100, snapshot.TargetBufferMs);
        Assert.Equal(10, snapshot.DroppedMs);
        Assert.Equal(5, snapshot.SilenceMs);
        Assert.Equal(0, snapshot.DecodeErrors);
    }

    [Fact]
    public void BytesPerMillisecond_MatchesSinkFormat()
    {
        Assert.Equal(48_000 * 2 * sizeof(short) / 1000, AudioStatistics.BytesPerMillisecond);
        Assert.Equal(2, AudioStatistics.BytesPerSample);
    }

    [Fact]
    public void ArrivalClock_ReportsMinimumOffset()
    {
        var clock = new ArrivalClock();
        Assert.True(double.IsNaN(clock.OffsetMs));

        var nowUs = Stopwatch.GetTimestamp() * 1_000_000L / Stopwatch.Frequency;
        clock.Observe(nowUs - 250_000);
        clock.Observe(nowUs - 50_000);

        // The minimum offset is the least-delayed arrival (the baseline transport latency).
        Assert.InRange(clock.OffsetMs, 40, 90);
    }

    [Fact]
    public void ArrivalClock_ResetsOnBackwardsPts()
    {
        var clock = new ArrivalClock();
        var nowUs = Stopwatch.GetTimestamp() * 1_000_000L / Stopwatch.Frequency;
        clock.Observe(nowUs - 100_000);
        var first = clock.OffsetMs;
        clock.Observe(1_000); // capture clock restarted

        Assert.True(double.IsFinite(clock.OffsetMs));
        Assert.NotEqual(first, clock.OffsetMs);
        Assert.True(clock.OffsetMs > 100);
    }

    [Fact]
    public void AudioPacketHeader_RoundTrips()
    {
        var config = PacketHeader.ParseMedia(WriteHeader(0, 12, isConfig: true));
        Assert.True(config.IsConfig);
        Assert.Equal(12, config.Size);

        var media = PacketHeader.ParseMedia(WriteHeader(1_234_567, 640, isConfig: false));
        Assert.False(media.IsConfig);
        Assert.Equal(1_234_567, media.Pts);
        Assert.Equal(640, media.Size);
    }

    private static byte[] WriteHeader(long pts, int size, bool isConfig)
    {
        var header = new byte[PacketHeader.Length];
        var flags = (ulong)pts | (isConfig ? 1UL << 62 : 0);
        BinaryPrimitives.WriteUInt64BigEndian(header, flags);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(8), size);
        return header;
    }
}
