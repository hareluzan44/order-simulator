using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using OrderSimulator.Tests.Support;

namespace OrderSimulator.Tests.Application;

public class SwaggerTests(OrderApiFactory factory) : IClassFixture<OrderApiFactory>
{
    private readonly WebApplicationFactory<Program> _development =
        factory.WithWebHostBuilder(builder => builder.UseEnvironment("Development"));

    [Fact] // AC15
    public async Task Development_serves_swagger_ui_without_a_key()
    {
        var response = await _development.CreateClient().GetAsync("/swagger/index.html");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact] // AC15
    public async Task Swagger_document_lists_the_endpoints_and_the_api_key_header()
    {
        var document = await _development.CreateClient().GetFromJsonAsync<JsonObject>("/swagger/v1/swagger.json");

        Assert.NotNull(document!["paths"]!["/api/orders/process"]!["post"]);
        Assert.NotNull(document["paths"]!["/api/orders/stats"]!["get"]);
        Assert.Equal("X-API-Key", (string?)document["components"]!["securitySchemes"]!["ApiKey"]!["name"]);
        Assert.NotNull(document["security"]![0]!["ApiKey"]);
    }

    [Theory] // AC15
    [InlineData("/swagger/index.html")]
    [InlineData("/swagger/v1/swagger.json")]
    public async Task Production_does_not_serve_swagger_even_with_a_valid_key(string path)
    {
        var response = await factory.CreateClientFor("customer-1").GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
