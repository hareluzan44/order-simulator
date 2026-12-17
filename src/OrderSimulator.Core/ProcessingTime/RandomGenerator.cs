using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace OrderSimulator.Core.ProcessingTime;

/// <summary>
/// Safe as a Singleton because Random.Shared is thread-safe (a private "new Random()" would not be),
/// and because a settings change replaces one reference, so Min and Max always belong together.
/// </summary>
public sealed partial class RandomGenerator : IRandomGenerator, IDisposable
{
    private readonly ILogger<RandomGenerator> _logger;
    private readonly IDisposable? _subscription;
    private volatile ProcessingOptions _options;

    // IOptionsMonitor, because IOptions never changes and IOptionsSnapshot is Scoped.
    public RandomGenerator(IOptionsMonitor<ProcessingOptions> monitor, ILogger<RandomGenerator> logger)
    {
        _logger = logger;
        _options = monitor.CurrentValue;
        if (!_options.IsValid)
        {
            throw new InvalidOperationException(
                $"Processing: the range {_options.MinMilliseconds}-{_options.MaxMilliseconds} ms is invalid.");
        }

        _subscription = monitor.OnChange(Apply);
    }

    public TimeSpan NextProcessingDuration()
    {
        var options = _options;
        var milliseconds = Random.Shared.Next(options.MinMilliseconds, options.MaxMilliseconds + 1);
        LogChosen(milliseconds, options.MinMilliseconds, options.MaxMilliseconds);
        return TimeSpan.FromMilliseconds(milliseconds);
    }

    public void Dispose() => _subscription?.Dispose();

    // A mistake in a running service must not break it, so the last valid range stays in use.
    private void Apply(ProcessingOptions options)
    {
        if (!options.IsValid)
        {
            LogIgnored(options.MinMilliseconds, options.MaxMilliseconds);
            return;
        }

        _options = options;
        LogChanged(options.MinMilliseconds, options.MaxMilliseconds);
    }

    #region Logs

    [LoggerMessage(LogLevel.Trace, "Chose {DurationMs} ms from the range {Min}-{Max} ms")]
    private partial void LogChosen(int durationMs, int min, int max);

    [LoggerMessage(LogLevel.Information, "Processing range is now {Min}-{Max} ms")]
    private partial void LogChanged(int min, int max);

    [LoggerMessage(LogLevel.Warning, "Processing range {Min}-{Max} ms is invalid and was ignored")]
    private partial void LogIgnored(int min, int max);

    #endregion
}
