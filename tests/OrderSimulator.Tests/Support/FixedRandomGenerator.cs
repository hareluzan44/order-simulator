using OrderSimulator.Core.ProcessingTime;

namespace OrderSimulator.Tests.Support;

/// <summary>Always returns the same duration, and reports when an order asks for one.</summary>
public sealed class FixedRandomGenerator(TimeSpan duration) : IRandomGenerator
{
    private readonly SemaphoreSlim _called = new(0);

    public TimeSpan NextProcessingDuration()
    {
        _called.Release();
        return duration;
    }

    public async Task WaitForCallAsync() =>
        Assert.True(await _called.WaitAsync(TimeSpan.FromSeconds(10)), "No order started processing.");
}
