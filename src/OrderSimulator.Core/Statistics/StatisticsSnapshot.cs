namespace OrderSimulator.Core.Statistics;

/// <param name="LastProcessingMs">The newest durations, newest first. 5 by default.</param>
public sealed record StatisticsSnapshot(
    long TotalProcessed,
    double AverageProcessingMs,
    IReadOnlyList<double> LastProcessingMs);
