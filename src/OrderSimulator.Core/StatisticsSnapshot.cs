namespace OrderSimulator.Core;

/// <param name="LastProcessingMs">Up to 5 durations, newest first.</param>
public sealed record StatisticsSnapshot(
    long TotalProcessed,
    double AverageProcessingMs,
    IReadOnlyList<double> LastProcessingMs);
