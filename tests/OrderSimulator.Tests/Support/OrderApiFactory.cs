using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using OrderSimulator.Core.ProcessingTime;

namespace OrderSimulator.Tests.Support;

/// <summary>
/// Runs the real API in memory, with API keys generated for each run.
/// This is the only test code that knows how users authenticate.
/// </summary>
public sealed class OrderApiFactory : WebApplicationFactory<Program>
{
    public const string Operator = "operator";
    public const string UserWithoutPermissions = "no-permissions";
    public static readonly string[] Customers = [.. Enumerable.Range(1, 20).Select(i => $"customer-{i}")];

    private readonly Dictionary<string, string> _keys = Customers
        .Append(Operator)
        .Append(UserWithoutPermissions)
        .ToDictionary(user => user, _ => RandomNumberGenerator.GetHexString(64));

    public string Environment { get; init; } = "Production"; // no demo keys
    public IRandomGenerator? Random { get; init; }
    public TimeProvider? Time { get; init; }

    public Dictionary<string, string> Settings { get; init; } = [];

    /// <summary>Lets a test register a service with the wrong lifetime.</summary>
    public Action<IServiceCollection>? OverrideServices { get; init; }

    public HttpClient CreateClientFor(string userId) => CreateClientWithKey(_keys[userId]);

    public HttpClient CreateClientWithKey(string key)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-API-Key", key);
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(Environment);

        foreach (var (index, (user, key)) in _keys.Index())
        {
            var entry = $"Authentication:ApiKey:Keys:{index}";
            builder.UseSetting($"{entry}:UserId", user);
            builder.UseSetting($"{entry}:KeyHash", Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))));
            if (Customers.Contains(user)) builder.UseSetting($"{entry}:Scopes:0", "orders:process");
            if (user == Operator) builder.UseSetting($"{entry}:Roles:0", "operations");
        }

        foreach (var (name, value) in Settings)
        {
            builder.UseSetting(name, value);
        }

        builder.ConfigureTestServices(services =>
        {
            if (Random is not null) services.AddSingleton(Random);
            if (Time is not null) services.AddSingleton(Time);
            OverrideServices?.Invoke(services);
        });
    }
}
