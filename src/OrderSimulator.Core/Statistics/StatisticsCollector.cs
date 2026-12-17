using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace OrderSimulator.Core.Statistics;

/// <summary>Application-wide statistics. Must be a Singleton, so every member must be thread-safe.</summary>
public sealed partial class StatisticsCollector : IDisposable
{
    public const string MeterName = "OrderSimulator";

    // One lock for all four fields, so a snapshot never mixes two states.
    // Only short in-memory work happens inside it: no I/O, logging or await.
    private readonly Lock _lock = new();
    private readonly Queue<TimeSpan> _recent = new(); // oldest first
    private int _recentCapacity;
    private long _count;
    private TimeSpan _sum;

    private readonly Counter<long> _processedCounter;
    private readonly Histogram<double> _durationHistogram;
    private readonly ILogger<StatisticsCollector> _logger;
    private readonly IDisposable? _subscription;

    public StatisticsCollector(
        IMeterFactory meters,
        IOptionsMonitor<StatisticsOptions> monitor,
        ILogger<StatisticsCollector> logger)
    {
        var meter = meters.Create(MeterName);
        _processedCounter = meter.CreateCounter<long>("orders.processed", "{order}", "Orders completed");
        _durationHistogram = meter.CreateHistogram("orders.processing.duration", "s", "Time to process an order",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.15, 0.2, 0.25, 0.5, 1] });

        _logger = logger;
        var options = monitor.CurrentValue;
        if (!options.IsValid)
        {
            throw new InvalidOperationException($"Statistics: RecentCapacity {options.RecentCapacity} is invalid.");
        }

        _recentCapacity = options.RecentCapacity;
        _subscription = monitor.OnChange(Apply);
    }

    public void Record(TimeSpan duration)
    {
        long total;
        lock (_lock)
        {
            _recent.Enqueue(duration);
            RemoveOldest();
            total = ++_count;
            _sum += duration;
        }

        // Outside the lock: metrics and logs are thread-safe, and a slow listener must not block other requests.
        _processedCounter.Add(1);
        _durationHistogram.Record(duration.TotalSeconds);
        LogRecorded(duration.TotalMilliseconds, total);
    }

    public StatisticsSnapshot GetSnapshot()
    {
        StatisticsSnapshot snapshot;
        lock (_lock)
        {
            var recent = _recent.Select(duration => duration.TotalMilliseconds).Reverse().ToArray();
            var average = _count == 0 ? 0 : _sum.TotalMilliseconds / _count;
            snapshot = new StatisticsSnapshot(_count, average, recent);
        }

        LogRead(snapshot.TotalProcessed, snapshot.AverageProcessingMs);
        return snapshot;
    }

    public void Dispose() => _subscription?.Dispose();

    // A mistake in a running service must not break it, so the last valid number stays in use.
    private void Apply(StatisticsOptions options)
    {
        if (!options.IsValid)
        {
            LogIgnored(options.RecentCapacity);
            return;
        }

        lock (_lock)
        {
            _recentCapacity = options.RecentCapacity;
            RemoveOldest();
        }

        LogChanged(options.RecentCapacity);
    }

    /// <summary>Call only inside the lock.</summary>
    private void RemoveOldest()
    {
        while (_recent.Count > _recentCapacity)
        {
            _recent.Dequeue();
        }
    }

    #region Logs

    [LoggerMessage(LogLevel.Trace, "Recorded {DurationMs} ms, {Total} orders in total")]
    private partial void LogRecorded(double durationMs, long total);

    [LoggerMessage(LogLevel.Trace, "Statistics read: {Total} orders, average {AverageMs} ms")]
    private partial void LogRead(long total, double averageMs);

    [LoggerMessage(LogLevel.Information, "Statistics now keep the last {Capacity} durations")]
    private partial void LogChanged(int capacity);

    [LoggerMessage(LogLevel.Warning, "Statistics: RecentCapacity {Capacity} is invalid and was ignored")]
    private partial void LogIgnored(int capacity);

    #endregion
}
