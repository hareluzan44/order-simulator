using System.Diagnostics.Metrics;

namespace OrderSimulator.Core;

/// <summary>Application-wide statistics. Must be a Singleton, so every member must be thread-safe.</summary>
public sealed class StatisticsCollector
{
    public const string MeterName = "OrderSimulator";
    private const int RecentCapacity = 5;

    // One lock for all three fields, so a snapshot never mixes two states.
    // Only short in-memory work happens inside it: no I/O, logging or await.
    private readonly Lock _lock = new();
    private readonly TimeSpan[] _recent = new TimeSpan[RecentCapacity]; // ring buffer
    private long _count;
    private TimeSpan _sum;

    private readonly Counter<long> _processedCounter;
    private readonly Histogram<double> _durationHistogram;

    public StatisticsCollector(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        _processedCounter = meter.CreateCounter<long>("orders.processed", "{order}", "Orders completed");
        _durationHistogram = meter.CreateHistogram("orders.processing.duration", "s", "Time to process an order",
            advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.05, 0.1, 0.15, 0.2, 0.25, 0.5, 1] });
    }

    public void Record(TimeSpan duration)
    {
        lock (_lock)
        {
            _recent[_count % RecentCapacity] = duration;
            _count++;
            _sum += duration;
        }

        // Outside the lock: instruments are thread-safe, and a slow listener must not block other requests.
        _processedCounter.Add(1);
        _durationHistogram.Record(duration.TotalSeconds);
    }

    public StatisticsSnapshot GetSnapshot()
    {
        lock (_lock)
        {
            var recent = new double[Math.Min(_count, RecentCapacity)];
            for (var i = 0; i < recent.Length; i++)
            {
                recent[i] = _recent[(_count - 1 - i) % RecentCapacity].TotalMilliseconds;
            }

            var average = _count == 0 ? 0 : _sum.TotalMilliseconds / _count;
            return new StatisticsSnapshot(_count, average, recent);
        }
    }
}
