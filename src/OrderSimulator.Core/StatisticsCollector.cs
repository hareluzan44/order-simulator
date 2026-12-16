namespace OrderSimulator.Core;

/// <summary>Application-wide statistics. Must be a Singleton, so every member must be thread-safe.</summary>
public sealed class StatisticsCollector
{
    private const int RecentCapacity = 5;

    // One lock for all three fields, so a snapshot never mixes two states.
    // Only short in-memory work happens inside it: no I/O, logging or await.
    private readonly Lock _lock = new();
    private readonly TimeSpan[] _recent = new TimeSpan[RecentCapacity]; // ring buffer
    private long _count;
    private TimeSpan _sum;

    public void Record(TimeSpan duration)
    {
        lock (_lock)
        {
            _recent[_count % RecentCapacity] = duration;
            _count++;
            _sum += duration;
        }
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
