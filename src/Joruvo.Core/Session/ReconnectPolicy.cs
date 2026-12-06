namespace Joruvo.Core.Session;

/// <summary>
/// Backoff schedule used when a mirror session drops (USB unplugged, Wi-Fi hiccup, server crash).
/// Pure logic so the retry timing can be unit tested without adb or a device.
/// </summary>
public sealed class ReconnectPolicy
{
    /// <summary>Retry forever; the App is expected to stop when the user closes the window.</summary>
    public static ReconnectPolicy Default { get; } = new();

    /// <summary>Maximum retries after the first failure; 0 (or negative) means unlimited.</summary>
    public int MaxAttempts { get; init; }

    public TimeSpan InitialDelay { get; init; } = TimeSpan.FromSeconds(1);

    public TimeSpan MaxDelay { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Multiplier between consecutive retries (1.6 → 1s, 1.6s, 2.56s, …).</summary>
    public double DelayFactor { get; init; } = 1.6;

    public bool IsUnlimited => MaxAttempts <= 0;

    /// <summary>Delay before retry number <paramref name="attempt"/> (1 = first retry).</summary>
    public TimeSpan GetDelay(int attempt)
    {
        if (attempt < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(attempt), attempt, "Attempt numbers start at 1.");
        }

        var milliseconds = InitialDelay.TotalMilliseconds * Math.Pow(DelayFactor, attempt - 1);
        if (double.IsNaN(milliseconds) || milliseconds <= 0)
        {
            return MaxDelay;
        }

        return TimeSpan.FromMilliseconds(Math.Min(milliseconds, MaxDelay.TotalMilliseconds));
    }

    public bool ShouldRetry(int attempt)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(attempt);
        return IsUnlimited || attempt <= MaxAttempts;
    }
}
