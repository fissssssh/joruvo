using System.Diagnostics;
using Joruvo.Media;

namespace Joruvo.Media.Tests;

public sealed class VideoStatisticsTests
{
    [Fact]
    public void Snapshot_ReflectsCounters()
    {
        var statistics = new VideoStatistics();
        statistics.OnPacket(1000);
        statistics.OnPacket(2000);

        var ticksPerMs = Stopwatch.Frequency / 1000.0;
        statistics.OnDecode((long)(8 * ticksPerMs), 2);
        statistics.OnPresented();
        statistics.SetVideoSize(1920, 1080);
        statistics.SetHardware(true);

        var snapshot = statistics.Snapshot();

        Assert.Equal(2, snapshot.Packets);
        Assert.Equal(3000, snapshot.Bytes);
        Assert.Equal(2, snapshot.DecodedFrames);
        Assert.Equal(1, snapshot.PresentedFrames);
        Assert.Equal(1920, snapshot.Width);
        Assert.Equal(1080, snapshot.Height);
        Assert.True(snapshot.Hardware);
        Assert.InRange(snapshot.AverageDecodeMs, 3.9, 4.1);
        Assert.InRange(snapshot.MaxDecodeMs, 7.9, 8.1);
        Assert.True(snapshot.BitrateMbps >= 0);
    }

    [Fact]
    public void OnDecode_IgnoresPacketsWithoutFrames()
    {
        var statistics = new VideoStatistics();
        statistics.OnDecode(Stopwatch.Frequency, 0);

        var snapshot = statistics.Snapshot();
        Assert.Equal(0, snapshot.DecodedFrames);
        Assert.Equal(0, snapshot.AverageDecodeMs);
    }
}
