using Joruvo.Core.Session;

namespace Joruvo.Core.Tests;

public sealed class ReconnectPolicyTests
{
    [Fact]
    public void DefaultPolicy_RetriesForeverWithCappedBackoff()
    {
        var policy = ReconnectPolicy.Default;

        Assert.True(policy.IsUnlimited);
        Assert.Equal(TimeSpan.FromSeconds(1), policy.GetDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(1.6), policy.GetDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(2.56), policy.GetDelay(3));
        Assert.Equal(TimeSpan.FromSeconds(10), policy.GetDelay(30));
        Assert.True(policy.ShouldRetry(1000));
    }

    [Fact]
    public void MaxAttempts_StopsRetrying()
    {
        var policy = new ReconnectPolicy
        {
            MaxAttempts = 3,
            InitialDelay = TimeSpan.FromMilliseconds(250),
            DelayFactor = 2,
            MaxDelay = TimeSpan.FromSeconds(2),
        };

        Assert.False(policy.IsUnlimited);
        Assert.True(policy.ShouldRetry(3));
        Assert.False(policy.ShouldRetry(4));
        Assert.Equal(TimeSpan.FromMilliseconds(250), policy.GetDelay(1));
        Assert.Equal(TimeSpan.FromMilliseconds(500), policy.GetDelay(2));
        Assert.Equal(TimeSpan.FromSeconds(1), policy.GetDelay(3));
        Assert.Equal(TimeSpan.FromSeconds(2), policy.GetDelay(4));
    }

    [Fact]
    public void GetDelay_RejectsNonPositiveAttempt()
    {
        var policy = new ReconnectPolicy();
        Assert.Throws<ArgumentOutOfRangeException>(() => policy.GetDelay(0));
    }

    [Fact]
    public void ShouldRetry_RejectsNegativeAttempt()
    {
        var policy = new ReconnectPolicy();
        Assert.Throws<ArgumentOutOfRangeException>(() => policy.ShouldRetry(-1));
    }
}
