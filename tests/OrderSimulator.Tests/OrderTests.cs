using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;

namespace OrderSimulator.Tests;

public class OrderTests
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10); // a broken test must fail, not hang

    [Fact]
    public async Task Processing_returns_the_order_the_user_and_the_duration()
    {
        await using var api = new OrderApiFactory { Random = new FixedRandomGenerator(Duration) };
        var orderId = Guid.NewGuid();

        var response = await ProcessAsync(api.CreateClientFor("customer-1"), orderId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal(orderId, (Guid)result["orderId"]!);
        Assert.Equal("customer-1", (string?)result["processedBy"]);
        Assert.NotEqual(Guid.Empty, (Guid)result["correlationId"]!);
        Assert.True((double)result["processingTimeMs"]! > 0);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "orderId": "not-a-guid" }""")]
    public async Task Missing_or_malformed_order_id_gets_400(string body)
    {
        await using var api = new OrderApiFactory();

        var response = await api.CreateClientFor("customer-1").PostAsync(
            "/api/orders/process", new StringContent(body, System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact] // AC2
    public async Task Parallel_orders_are_all_counted_exactly_once()
    {
        const int orders = 200;
        await using var api = new OrderApiFactory { Random = new FixedRandomGenerator(Duration) };
        var clients = OrderApiFactory.Customers.Select(api.CreateClientFor).ToArray();

        var responses = await Task.WhenAll(Enumerable.Range(0, orders)
            .Select(i => ProcessAsync(clients[i % clients.Length], Guid.NewGuid())));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var stats = await GetStatsAsync(api);
        Assert.Equal(orders, (int)stats["totalProcessed"]!);
        Assert.Equal(5, stats["lastProcessingMs"]!.AsArray().Count);
    }

    // Time stands still until the test moves it. If processing ignored the cancellation,
    // the first request would still be waiting and the test would time out.
    [Fact] // AC5
    public async Task Cancelled_request_stops_processing_and_is_not_counted()
    {
        var random = new FixedRandomGenerator(Duration);
        var time = new FakeTimeProvider();
        await using var api = new OrderApiFactory { Random = random, Time = time };
        var client = api.CreateClientFor("customer-1");
        using var cancellation = new CancellationTokenSource();

        var cancelled = ProcessAsync(client, Guid.NewGuid(), cancellation.Token);
        await random.WaitForCallAsync();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(Timeout));

        var completed = ProcessAsync(client, Guid.NewGuid());
        await random.WaitForCallAsync();
        for (var i = 0; i < 1000 && !completed.IsCompleted; i++)
        {
            time.Advance(Duration); // repeated, because the order may not have started its delay yet
            await Task.Delay(5);
        }

        Assert.Equal(HttpStatusCode.OK, (await completed.WaitAsync(Timeout)).StatusCode);
        Assert.Equal(1, (int)(await GetStatsAsync(api))["totalProcessed"]!);
    }

    private static Task<HttpResponseMessage> ProcessAsync(
        HttpClient client, Guid orderId, CancellationToken cancellationToken = default) =>
        client.PostAsJsonAsync("/api/orders/process", new { orderId }, cancellationToken);

    private static async Task<JsonObject> GetStatsAsync(OrderApiFactory api) =>
        (await api.CreateClientFor(OrderApiFactory.Operator).GetFromJsonAsync<JsonObject>("/api/orders/stats"))!;
}
