using Microsoft.Extensions.Options;

namespace OrderSimulator.Tests.Support;

/// <summary>Settings that a test can change, as if someone saved appsettings.json.</summary>
internal sealed class ChangeableOptions<T>(T initial) : IOptionsMonitor<T>
{
    private Action<T, string?>? _listener;

    public T CurrentValue { get; private set; } = initial;

    public T Get(string? name) => CurrentValue;

    public void Change(T options)
    {
        CurrentValue = options;
        _listener?.Invoke(options, null);
    }

    public IDisposable? OnChange(Action<T, string?> listener)
    {
        _listener = listener;
        return null;
    }
}
