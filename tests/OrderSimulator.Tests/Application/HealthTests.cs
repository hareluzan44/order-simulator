using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace OrderSimulator.Tests.Application;

public class HealthTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact] // AC8
    public async Task Health_returns_200_without_a_key()
    {
        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
