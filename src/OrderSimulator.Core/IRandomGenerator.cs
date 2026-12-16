namespace OrderSimulator.Core;

/// <summary>An interface so that tests can use fixed durations.</summary>
public interface IRandomGenerator
{
    TimeSpan NextProcessingDuration();
}
