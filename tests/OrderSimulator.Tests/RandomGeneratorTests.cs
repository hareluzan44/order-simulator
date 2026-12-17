using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using OrderSimulator.Core;

namespace OrderSimulator.Tests;

public class RandomGeneratorTests
{
    private readonly FakeLogger<RandomGenerator> _logger = new();
    private readonly ChangeableOptions _settings = new(new() { MinMilliseconds = 50, MaxMilliseconds = 250 });

    [Fact]
    public void Parallel_calls_return_varied_durations_within_the_range()
    {
        using var generator = new RandomGenerator(_settings, _logger);

        var durations = Generate(generator);

        Assert.All(durations, ms => Assert.InRange(ms, 50, 250));
        Assert.True(durations.Distinct().Count() > 100);
    }

    [Fact] // AC18
    public void New_range_applies_without_creating_a_new_generator()
    {
        using var generator = new RandomGenerator(_settings, _logger);

        _settings.Change(new() { MinMilliseconds = 1000, MaxMilliseconds = 1010 });

        Assert.All(Generate(generator), ms => Assert.InRange(ms, 1000, 1010));
    }

    [Theory] // AC18
    [InlineData(300, 100)]
    [InlineData(-1, 100)]
    [InlineData(0, int.MaxValue)]
    public void Invalid_new_range_is_logged_and_the_last_valid_one_stays(int min, int max)
    {
        using var generator = new RandomGenerator(_settings, _logger);

        _settings.Change(new() { MinMilliseconds = min, MaxMilliseconds = max });

        Assert.All(Generate(generator), ms => Assert.InRange(ms, 50, 250));
        Assert.Equal(LogLevel.Warning, _logger.LatestRecord.Level);
    }

    // Ranges 0-10 and 1000-1010 alternate. A mix of both would give a value between them, or an exception.
    [Fact] // AC18
    public async Task Minimum_and_maximum_always_belong_to_the_same_setting()
    {
        using var generator = new RandomGenerator(_settings, _logger);
        _settings.Change(new() { MinMilliseconds = 0, MaxMilliseconds = 10 });
        using var stop = new CancellationTokenSource();
        var changing = Task.Run(() =>
        {
            for (var high = true; !stop.IsCancellationRequested; high = !high)
            {
                _settings.Change(high
                    ? new() { MinMilliseconds = 1000, MaxMilliseconds = 1010 }
                    : new() { MinMilliseconds = 0, MaxMilliseconds = 10 });
            }
        });

        var durations = Generate(generator);
        await stop.CancelAsync();
        await changing;

        Assert.All(durations, ms => Assert.True(ms is (>= 0 and <= 10) or (>= 1000 and <= 1010)));
    }

    [Fact]
    public void Invalid_range_at_startup_is_rejected()
    {
        _settings.Change(new() { MinMilliseconds = 300, MaxMilliseconds = 100 });

        Assert.Throws<InvalidOperationException>(() => new RandomGenerator(_settings, _logger));
    }

    private static ConcurrentBag<double> Generate(RandomGenerator generator)
    {
        var durations = new ConcurrentBag<double>();
        Parallel.For(0, 100_000, _ => durations.Add(generator.NextProcessingDuration().TotalMilliseconds));
        return durations;
    }

    private sealed class ChangeableOptions(ProcessingOptions initial) : IOptionsMonitor<ProcessingOptions>
    {
        private Action<ProcessingOptions, string?>? _listener;

        public ProcessingOptions CurrentValue { get; private set; } = initial;

        public ProcessingOptions Get(string? name) => CurrentValue;

        public void Change(ProcessingOptions options)
        {
            CurrentValue = options;
            _listener?.Invoke(options, null);
        }

        public IDisposable? OnChange(Action<ProcessingOptions, string?> listener)
        {
            _listener = listener;
            return null;
        }
    }
}
