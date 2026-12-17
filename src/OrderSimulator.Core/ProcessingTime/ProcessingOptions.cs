namespace OrderSimulator.Core.ProcessingTime;

/// <summary>The range of the simulated processing time. Can be changed while the service runs.</summary>
public sealed class ProcessingOptions
{
    private const int OneMinute = 60_000;

    public int MinMilliseconds { get; set; } = 50;
    public int MaxMilliseconds { get; set; } = 250;

    public bool IsValid => MinMilliseconds >= 0 && MinMilliseconds <= MaxMilliseconds && MaxMilliseconds <= OneMinute;
}
