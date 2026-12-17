using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using OrderSimulator.Tests.Support;

namespace OrderSimulator.Tests.Observability;

public class TelemetryExportTests
{
    [Fact] // AC19
    public async Task Traces_and_metrics_reach_the_configured_endpoint()
    {
        var received = new ConcurrentBag<(string Path, string Body)>();
        await using var receiver = await StartReceiverAsync(received);

        await using (var api = CreateApiWithExport(receiver))
        {
            var response = await api.CreateClientFor("customer-1")
                .PostAsJsonAsync("/api/orders/process", new { orderId = Guid.NewGuid() });
            response.EnsureSuccessStatusCode();

            // Sends now what is normally sent every few seconds. The trace can end just after the client
            // has its response, so one attempt may be too early.
            api.Services.GetRequiredService<MeterProvider>().ForceFlush();
            for (var attempt = 0; attempt < 100 && !received.Any(IsOrderTrace); attempt++)
            {
                await Task.Delay(50);
                api.Services.GetRequiredService<TracerProvider>().ForceFlush();
            }
        }

        Assert.Contains(received, item => IsOrderTrace(item));
        Assert.Contains(received, item => item.Path == "/v1/metrics"
            && item.Body.Contains("orders.processed") && item.Body.Contains("orders.processing.duration"));
        Assert.All(received, item => Assert.Contains("order-simulator", item.Body));
    }

    [Fact] // AC19
    public async Task Logs_reach_the_configured_endpoint_with_full_text_and_correlation_id()
    {
        var received = new ConcurrentBag<(string Path, string Body)>();
        await using var receiver = await StartReceiverAsync(received);
        var orderId = Guid.NewGuid();
        string correlationId;

        await using (var api = CreateApiWithExport(receiver))
        {
            var response = await api.CreateClientFor("customer-1").PostAsJsonAsync("/api/orders/process", new { orderId });
            response.EnsureSuccessStatusCode();
            correlationId = response.Headers.GetValues("X-Correlation-ID").Single();

            // This line is written before the response, so one attempt is enough.
            api.Services.GetRequiredService<LoggerProvider>().ForceFlush();
        }

        var logs = string.Concat(received.Where(item => item.Path == "/v1/logs").Select(item => item.Body));
        Assert.Contains($"Order {orderId} completed in", logs);
        Assert.Contains(correlationId, logs);
    }

    [Fact]
    public async Task Nothing_is_exported_without_an_endpoint()
    {
        await using var api = new OrderApiFactory { Settings = new() { ["OTEL_EXPORTER_OTLP_ENDPOINT"] = "" } };

        Assert.Null(api.Services.GetService<TracerProvider>());
        Assert.Null(api.Services.GetService<MeterProvider>());
        Assert.Null(api.Services.GetService<LoggerProvider>());
    }

    private static OrderApiFactory CreateApiWithExport(WebApplication receiver) => new()
    {
        Random = new FixedRandomGenerator(TimeSpan.FromMilliseconds(10)),
        Settings = new()
        {
            ["OTEL_EXPORTER_OTLP_ENDPOINT"] = receiver.Urls.Single(),
            ["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf",
        },
    };

    private static bool IsOrderTrace((string Path, string Body) item) =>
        item.Path == "/v1/traces" && item.Body.Contains("/api/orders/process");

    // Text inside the binary format stays readable, so the test needs no parser.
    private static async Task<WebApplication> StartReceiverAsync(ConcurrentBag<(string, string)> received)
    {
        // Empty, because the default builder would load the service's own appsettings.json.
        var builder = WebApplication.CreateEmptyBuilder(new());
        builder.WebHost.UseKestrelCore();
        var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.Run(async http =>
        {
            using var body = new MemoryStream();
            await http.Request.Body.CopyToAsync(body);
            received.Add((http.Request.Path, Encoding.UTF8.GetString(body.ToArray())));
        });
        await app.StartAsync();
        return app;
    }
}
