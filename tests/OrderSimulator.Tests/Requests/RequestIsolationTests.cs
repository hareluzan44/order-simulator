using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using OrderSimulator.Core.Orders;
using OrderSimulator.Core.Requests;
using OrderSimulator.Tests.Support;

namespace OrderSimulator.Tests.Requests;

public class RequestIsolationTests
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(100);

    // Time stands still until every order is in progress, so the requests always overlap
    // and the result does not depend on the speed of the computer.
    [Fact] // AC1
    public async Task Parallel_users_each_get_their_own_identity_and_correlation_id()
    {
        var results = await ProcessInParallelAsync();

        Assert.Equal(OrderApiFactory.Customers, results.Select(result => (string?)result["processedBy"]));
        Assert.Equal(results.Length, results.Select(result => (Guid)result["correlationId"]!).Distinct().Count());
    }

    // Keeps the Part 4 bug reproducible after the fix. The service starts with scope validation
    // on, because RequestContext depends on nothing Scoped.
    [Fact] // AC12
    public async Task Singleton_context_passes_scope_validation_but_mixes_up_users()
    {
        var results = await ProcessInParallelAsync(services => services.AddSingleton<RequestContext>());

        Assert.Single(results.Select(result => (string?)result["processedBy"]).Distinct());
        Assert.Single(results.Select(result => (Guid)result["correlationId"]!).Distinct());
    }

    [Fact] // AC12
    public void Singleton_processor_holding_a_scoped_context_is_caught_by_scope_validation()
    {
        using var api = new OrderApiFactory { OverrideServices = services => services.AddSingleton<OrderProcessor>() };

        var error = Assert.Throws<AggregateException>(() => api.Services);

        Assert.Contains("Cannot consume scoped service 'OrderSimulator.Core.RequestContext'", error.Message);
    }

    private static async Task<JsonObject[]> ProcessInParallelAsync(Action<IServiceCollection>? overrideServices = null)
    {
        var random = new FixedRandomGenerator(Duration);
        var time = new FakeTimeProvider();
        await using var api = new OrderApiFactory { Random = random, Time = time, OverrideServices = overrideServices };

        var requests = OrderApiFactory.Customers.Select(user => ProcessAsync(api, user)).ToArray();
        foreach (var _ in requests)
        {
            await random.WaitForCallAsync();
        }

        return await time.AdvanceUntilCompletedAsync(Task.WhenAll(requests), Duration);
    }

    private static async Task<JsonObject> ProcessAsync(OrderApiFactory api, string user)
    {
        var response = await api.CreateClientFor(user)
            .PostAsJsonAsync("/api/orders/process", new { orderId = Guid.NewGuid() });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }
}
