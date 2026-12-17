namespace OrderSimulator.Core.Statistics;

/// <summary>Can be changed while the service runs.</summary>
public sealed class StatisticsOptions
{
    // Every snapshot copies this many values inside the lock, so the number must stay small.
    private const int Largest = 100;

    /// <summary>How many of the newest durations to keep.</summary>
    public int RecentCapacity { get; set; } = 5;

    public bool IsValid => RecentCapacity is >= 1 and <= Largest;
}
