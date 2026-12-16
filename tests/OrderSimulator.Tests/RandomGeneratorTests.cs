using System.Collections.Concurrent;
using OrderSimulator.Core;

namespace OrderSimulator.Tests;

public class RandomGeneratorTests
{
    [Fact]
    public void Parallel_calls_return_varied_durations_within_the_range()
    {
        var generator = new RandomGenerator();
        var durations = new ConcurrentBag<double>();

        Parallel.For(0, 100_000, _ => durations.Add(generator.NextProcessingDuration().TotalMilliseconds));

        Assert.All(durations, ms => Assert.InRange(ms, RandomGenerator.MinMilliseconds, RandomGenerator.MaxMilliseconds));
        Assert.True(durations.Distinct().Count() > 100);
    }
}
