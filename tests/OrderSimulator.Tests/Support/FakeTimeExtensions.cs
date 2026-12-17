using Microsoft.Extensions.Time.Testing;

namespace OrderSimulator.Tests.Support;

public static class FakeTimeExtensions
{
    /// <summary>
    /// Moves time forward until the task completes. Repeated, because an order may not have
    /// started its delay yet. Limited, because a broken test must fail and not hang.
    /// </summary>
    public static async Task<T> AdvanceUntilCompletedAsync<T>(this FakeTimeProvider time, Task<T> task, TimeSpan step)
    {
        for (var i = 0; i < 1000 && !task.IsCompleted; i++)
        {
            time.Advance(step);
            await Task.Delay(5);
        }

        return await task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
