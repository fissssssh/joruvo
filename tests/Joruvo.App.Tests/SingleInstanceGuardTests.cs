using System.Collections.Concurrent;

namespace Joruvo.App.Tests;

public sealed class SingleInstanceGuardTests
{
    [Fact]
    public void Acquire_BlocksAConcurrentInstanceAndAllowsReacquireAfterDispose()
    {
        var name = @"Local\Joruvo.Tests." + Guid.NewGuid().ToString("N");
        using var primary = SingleInstanceGuard.Acquire(name);
        Assert.True(primary.IsPrimary);

        var secondaryResult = new ConcurrentQueue<bool>();
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var secondary = SingleInstanceGuard.Acquire(name);
                secondaryResult.Enqueue(secondary.IsPrimary);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.Start();
        thread.Join();

        Assert.Null(failure);
        Assert.True(secondaryResult.TryPeek(out var isPrimary));
        Assert.False(isPrimary);

        primary.Dispose();
        using var reacquired = SingleInstanceGuard.Acquire(name);
        Assert.True(reacquired.IsPrimary);
    }
}
