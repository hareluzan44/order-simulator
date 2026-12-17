using System.Net;
using System.Net.Http.Json;
using OrderSimulator.Tests.Support;

namespace OrderSimulator.Tests.Authentication;

public class SecurityTests(OrderApiFactory factory) : IClassFixture<OrderApiFactory>
{
    private const string Process = "/api/orders/process";
    private const string Stats = "/api/orders/stats";

    [Theory] // AC6
    [InlineData("POST", Process)]
    [InlineData("GET", Stats)]
    public async Task Missing_key_gets_401(string method, string path)
    {
        var response = await SendAsync(factory.CreateClient(), method, path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory] // AC6
    [InlineData("POST", Process)]
    [InlineData("GET", Stats)]
    public async Task Unknown_key_gets_401(string method, string path)
    {
        var response = await SendAsync(factory.CreateClientWithKey("not-a-real-key"), method, path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory] // AC7
    [InlineData(OrderApiFactory.UserWithoutPermissions, "POST", Process)]
    [InlineData(OrderApiFactory.UserWithoutPermissions, "GET", Stats)]
    [InlineData(OrderApiFactory.Operator, "POST", Process)]
    [InlineData("customer-1", "GET", Stats)]
    public async Task Valid_key_without_the_permission_gets_403(string user, string method, string path)
    {
        var response = await SendAsync(factory.CreateClientFor(user), method, path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Paths_without_their_own_policy_require_a_key()
    {
        var response = await factory.CreateClient().GetAsync("/not-mapped");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST") request.Content = JsonContent.Create(new { orderId = Guid.NewGuid() });
        return client.SendAsync(request);
    }
}
