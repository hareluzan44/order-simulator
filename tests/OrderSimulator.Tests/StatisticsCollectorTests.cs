using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using OrderSimulator.Core;

namespace OrderSimulator.Tests;

public class StatisticsCollectorTests
{
    private readonly StatisticsCollector _statistics = new(new ServiceCollection()
        .AddMetrics()
        .BuildServiceProvider()
        .GetRequiredService<IMeterFactory>());

    [Fact]
    public void Snapshot_is_empty_before_any_order()
    {
        var snapshot = _statistics.GetSnapshot();

        Assert.Equal(0, snapshot.TotalProcessed);
        Assert.Equal(0, snapshot.AverageProcessingMs);
        Assert.Empty(snapshot.LastProcessingMs);
    }

    [Fact] // AC3
    public void Average_covers_all_orders_and_recent_keeps_the_last_five_newest_first()
    {
        foreach (var ms in new[] { 10, 20, 30, 40, 50, 60, 70 })
        {
            _statistics.Record(TimeSpan.FromMilliseconds(ms));
        }

        var snapshot = _statistics.GetSnapshot();

        Assert.Equal(7, snapshot.TotalProcessed);
        Assert.Equal(40, snapshot.AverageProcessingMs);
        Assert.Equal([70, 60, 50, 40, 30], snapshot.LastProcessingMs);
    }

    // Dedicated threads released together: Parallel.For finished too quickly to overlap reliably.
    [Fact] // AC4
    public void Parallel_writes_lose_no_updates()
    {
        const int threadCount = 8;
        const int ordersPerThread = 100_000;
        using var start = new Barrier(threadCount);

        var threads = Enumerable.Range(1, threadCount).Select(ms => new Thread(() =>
        {
            start.SignalAndWait();
            for (var i = 0; i < ordersPerThread; i++)
            {
                _statistics.Record(TimeSpan.FromMilliseconds(ms));
            }
        })).ToList();
        threads.ForEach(thread => thread.Start());
        threads.ForEach(thread => thread.Join());

        var snapshot = _statistics.GetSnapshot();
        Assert.Equal(threadCount * ordersPerThread, snapshot.TotalProcessed);
        Assert.Equal(4.5, snapshot.AverageProcessingMs); // each thread records its own number, 1 to 8 ms
    }

    // Every order takes 10 ms, so any average other than 10 means the count and the sum
    // were read at different moments.
    [Fact] // AC4
    public async Task Snapshots_read_during_writes_are_consistent()
    {
        _statistics.Record(TimeSpan.FromMilliseconds(10));
        var writing = Task.Run(() => Parallel.For(0, 500_000,
            _ => _statistics.Record(TimeSpan.FromMilliseconds(10))));

        do
        {
            var snapshot = _statistics.GetSnapshot();
            Assert.Equal(10, snapshot.AverageProcessingMs);
            Assert.Equal(Math.Min(snapshot.TotalProcessed, 5), snapshot.LastProcessingMs.Count);
        }
        while (!writing.IsCompleted);

        await writing;
    }
}
