using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace OrderSimulator.Tests.Application;

public class ScopeValidationTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    // By default ASP.NET Core validates scopes only in Development.
    [Fact]
    public void Production_rejects_a_scoped_service_resolved_from_the_root_provider()
    {
        using var production = factory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .ConfigureTestServices(services => services.AddScoped<ScopedProbe>()));

        Assert.Throws<InvalidOperationException>(
            () => production.Services.GetRequiredService<ScopedProbe>());
    }

    [Fact]
    public void Production_refuses_to_start_when_a_singleton_captures_a_scoped_service()
    {
        using var production = factory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .ConfigureTestServices(services => services
                .AddScoped<ScopedProbe>()
                .AddSingleton<CapturingProbe>()));

        Assert.Throws<AggregateException>(() => production.Services);
    }

    private sealed class ScopedProbe;

    private sealed class CapturingProbe(ScopedProbe scoped)
    {
        public ScopedProbe Scoped { get; } = scoped;
    }
}
