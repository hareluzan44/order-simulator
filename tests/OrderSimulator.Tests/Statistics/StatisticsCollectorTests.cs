using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using OrderSimulator.Core.Statistics;
using OrderSimulator.Tests.Support;

namespace OrderSimulator.Tests.Statistics;

public class StatisticsCollectorTests
{
    private readonly ChangeableOptions<StatisticsOptions> _settings = new(new());
    private readonly FakeLogger<StatisticsCollector> _logger = new();
    private readonly StatisticsCollector _statistics;

    public StatisticsCollectorTests()
    {
        // Up to a million calls: without this, the fake logger would keep a line for each.
        _logger.ControlLevel(LogLevel.Trace, enabled: false);
        _statistics = Create();
    }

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
        Record(10, 20, 30, 40, 50, 60, 70);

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

    [Fact] // AC18
    public void Smaller_number_keeps_the_newest_and_does_not_change_the_totals()
    {
        Record(10, 20, 30, 40, 50);

        _settings.Change(new() { RecentCapacity = 2 });

        var snapshot = _statistics.GetSnapshot();
        Assert.Equal([50, 40], snapshot.LastProcessingMs);
        Assert.Equal(5, snapshot.TotalProcessed);
        Assert.Equal(30, snapshot.AverageProcessingMs);
    }

    [Fact] // AC18
    public void Larger_number_keeps_what_is_there_and_fills_up_with_new_orders()
    {
        Record(10, 20, 30, 40, 50, 60);

        _settings.Change(new() { RecentCapacity = 7 });
        Record(70);

        Assert.Equal([70, 60, 50, 40, 30, 20], _statistics.GetSnapshot().LastProcessingMs);
    }

    [Theory] // AC18
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    public void Invalid_number_is_logged_and_ignored_while_running_but_rejected_at_startup(int capacity)
    {
        Record(10, 20, 30, 40, 50, 60);

        _settings.Change(new() { RecentCapacity = capacity });

        Assert.Equal([60, 50, 40, 30, 20], _statistics.GetSnapshot().LastProcessingMs);
        Assert.Equal(LogLevel.Warning, _logger.LatestRecord.Level);
        Assert.Throws<InvalidOperationException>(Create);
    }

    // The orders are numbered 1, 2, 3..., so the recent ones must always be consecutive.
    // If changing the number and recording touched the queue together, there would be gaps.
    [Fact] // AC18
    public async Task Changing_the_number_during_writes_does_not_damage_the_recent_orders()
    {
        const int orders = 1_000_000;
        var writing = Task.Run(() =>
        {
            for (var number = 1; number <= orders; number++) Record(number);
        });

        for (var small = true; !writing.IsCompleted; small = !small)
        {
            _settings.Change(new() { RecentCapacity = small ? 1 : 100 });
        }

        await writing;
        _settings.Change(new() { RecentCapacity = 5 });
        Record(orders + 1, orders + 2, orders + 3, orders + 4, orders + 5);

        var snapshot = _statistics.GetSnapshot();
        Assert.Equal(orders + 5, snapshot.TotalProcessed);
        Assert.Equal(Enumerable.Range(orders + 1, 5).Reverse().Select(number => (double)number), snapshot.LastProcessingMs);
    }

    private void Record(params int[] milliseconds)
    {
        foreach (var ms in milliseconds)
        {
            _statistics.Record(TimeSpan.FromMilliseconds(ms));
        }
    }

    private StatisticsCollector Create() => new(
        new ServiceCollection().AddMetrics().BuildServiceProvider().GetRequiredService<IMeterFactory>(),
        _settings,
        _logger);
}
