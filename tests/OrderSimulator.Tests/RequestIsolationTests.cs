using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;

namespace OrderSimulator.Tests;

public class RequestIsolationTests
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(100);

    // Time stands still until every order is in progress, so the requests always overlap
    // and the result does not depend on the speed of the computer.
    [Fact] // AC1
    public async Task Parallel_users_each_get_their_own_identity_and_correlation_id()
    {
        var random = new FixedRandomGenerator(Duration);
        var time = new FakeTimeProvider();
        await using var api = new OrderApiFactory { Random = random, Time = time };

        var requests = OrderApiFactory.Customers.Select(user => ProcessAsync(api, user)).ToArray();
        foreach (var _ in requests)
        {
            await random.WaitForCallAsync();
        }

        var results = await time.AdvanceUntilCompletedAsync(Task.WhenAll(requests), Duration);

        Assert.Equal(OrderApiFactory.Customers, results.Select(result => (string?)result["processedBy"]));
        Assert.Equal(results.Length, results.Select(result => (Guid)result["correlationId"]!).Distinct().Count());
    }

    private static async Task<JsonObject> ProcessAsync(OrderApiFactory api, string user)
    {
        var response = await api.CreateClientFor(user)
            .PostAsJsonAsync("/api/orders/process", new { orderId = Guid.NewGuid() });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }
}
