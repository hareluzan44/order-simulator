using System.Net;
using System.Net.Http.Json;
using OrderSimulator.Tests.Support;

namespace OrderSimulator.Tests.RateLimiting;

public class RateLimitTests
{
    private const int Limit = 3;

    // The bucket refills once an hour, so the result does not depend on how fast the test runs.
    private static readonly Dictionary<string, string> SmallBucket = new()
    {
        ["RateLimiting:TokenLimit"] = Limit.ToString(),
        ["RateLimiting:TokensPerPeriod"] = "1",
        ["RateLimiting:ReplenishmentPeriod"] = "01:00:00",
    };

    [Fact] // AC17
    public async Task User_over_the_limit_gets_429_and_other_users_are_not_affected()
    {
        await using var api = new OrderApiFactory
        {
            Random = new FixedRandomGenerator(TimeSpan.FromMilliseconds(10)),
            Settings = SmallBucket,
        };
        var busyUser = api.CreateClientFor("customer-1");

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ProcessAsync(busyUser)));
        var otherUser = await ProcessAsync(api.CreateClientFor("customer-2"));

        Assert.Equal(Limit, responses.Count(response => response.StatusCode == HttpStatusCode.OK));
        var rejected = responses.Where(response => response.StatusCode == HttpStatusCode.TooManyRequests).ToArray();
        Assert.Equal(10 - Limit, rejected.Length);
        Assert.All(rejected, response => Assert.True(response.Headers.RetryAfter?.Delta > TimeSpan.Zero));
        Assert.All(rejected, response => Assert.True(response.Headers.Contains("X-Correlation-ID")));
        Assert.Equal(HttpStatusCode.OK, otherUser.StatusCode);
    }

    [Fact]
    public async Task Health_is_never_limited()
    {
        await using var api = new OrderApiFactory { Settings = SmallBucket };
        var client = api.CreateClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.GetAsync("/health")));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
    }

    [Fact]
    public async Task Service_does_not_start_with_a_limit_of_zero()
    {
        await using var api = new OrderApiFactory { Settings = new() { ["RateLimiting:TokenLimit"] = "0" } };

        Assert.ThrowsAny<Exception>(() => api.CreateClient());
    }

    private static Task<HttpResponseMessage> ProcessAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/orders/process", new { orderId = Guid.NewGuid() });
}
