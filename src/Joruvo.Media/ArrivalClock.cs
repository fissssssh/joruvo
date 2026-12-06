using System.Diagnostics;

namespace Joruvo.Media;

/// <summary>
/// Tracks how long a stream's packets take to arrive relative to their device PTS
/// (<c>arrival - pts</c>). Taking the minimum over a window removes network jitter and gives a
/// stable estimate of the transport + buffering offset. Comparing the audio and video offsets
/// yields an A/V skew estimate without a shared wall clock.
/// </summary>
public sealed class ArrivalClock
{
    private long _minimumOffsetUs = long.MaxValue;
    private long _lastPtsUs = long.MinValue;

    /// <summary>Observes a packet PTS (microseconds, device clock). Config packets pass 0.</summary>
    public void Observe(long ptsUs)
    {
        if (ptsUs <= 0)
        {
            return;
        }

        // A backwards jump means the capture clock restarted (rotation / new encoder session).
        if (ptsUs < Volatile.Read(ref _lastPtsUs))
        {
            Reset();
        }

        Volatile.Write(ref _lastPtsUs, ptsUs);

        var nowUs = Stopwatch.GetTimestamp() * 1_000_000L / Stopwatch.Frequency;
        var offsetUs = nowUs - ptsUs;
        var current = Volatile.Read(ref _minimumOffsetUs);
        while (offsetUs < current)
        {
            var previous = Interlocked.CompareExchange(ref _minimumOffsetUs, offsetUs, current);
            if (previous == current)
            {
                break;
            }

            current = previous;
        }
    }

    /// <summary>
    /// Minimum <c>arrival - pts</c> offset in milliseconds; <see cref="double.NaN"/> until the
    /// first packet with a valid PTS is observed.
    /// </summary>
    public double OffsetMs
    {
        get
        {
            var value = Volatile.Read(ref _minimumOffsetUs);
            return value == long.MaxValue ? double.NaN : value / 1000.0;
        }
    }

    public void Reset()
    {
        Volatile.Write(ref _minimumOffsetUs, long.MaxValue);
        Volatile.Write(ref _lastPtsUs, long.MinValue);
    }
}
