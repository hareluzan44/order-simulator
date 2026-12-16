namespace OrderSimulator.Core;

/// <summary>
/// Safe as a Singleton only because Random.Shared is thread-safe.
/// A private "new Random()" field here would not be.
/// </summary>
public sealed class RandomGenerator : IRandomGenerator
{
    public const int MinMilliseconds = 50;
    public const int MaxMilliseconds = 250;

    public TimeSpan NextProcessingDuration() =>
        TimeSpan.FromMilliseconds(Random.Shared.Next(MinMilliseconds, MaxMilliseconds + 1));
}
