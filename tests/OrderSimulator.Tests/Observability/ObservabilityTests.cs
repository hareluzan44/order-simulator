using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using OrderSimulator.Core.ProcessingTime;
using OrderSimulator.Tests.Support;

namespace OrderSimulator.Tests.Observability;

public class ObservabilityTests
{
    private const string CorrelationHeader = "X-Correlation-ID";
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(10);

    [Theory] // AC9
    [InlineData("customer-1", HttpStatusCode.OK)]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    [InlineData(OrderApiFactory.Operator, HttpStatusCode.Forbidden)]
    public async Task Every_response_has_its_own_correlation_id_and_ignores_the_clients(string? user, HttpStatusCode expected)
    {
        await using var api = new OrderApiFactory { Random = new FixedRandomGenerator(Duration) };
        var client = user is null ? api.CreateClient() : api.CreateClientFor(user);
        var clientId = Guid.NewGuid();
        client.DefaultRequestHeaders.Add(CorrelationHeader, clientId.ToString());

        var first = await ProcessAsync(client);
        var second = await ProcessAsync(client);

        Assert.Equal(expected, first.StatusCode);
        Assert.NotEqual(clientId, CorrelationIdOf(first));
        Assert.NotEqual(CorrelationIdOf(first), CorrelationIdOf(second));
    }

    [Fact] // AC9
    public async Task Server_error_has_a_correlation_id_and_hides_internal_details()
    {
        await using var api = new OrderApiFactory { Random = new BrokenRandomGenerator() };

        var response = await ProcessAsync(api.CreateClientFor("customer-1"));

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.NotEqual(Guid.Empty, CorrelationIdOf(response));
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(BrokenRandomGenerator.Secret, await response.Content.ReadAsStringAsync());
    }

    [Fact] // AC10
    public async Task Every_log_line_carries_the_correlation_id_of_its_request()
    {
        await using var api = new OrderApiFactory
        {
            Random = new FixedRandomGenerator(Duration),
            OverrideServices = services => services.AddFakeLogging(),
        };
        var clients = OrderApiFactory.Customers.Select(api.CreateClientFor)
            .Append(api.CreateClient())                            // 401
            .Append(api.CreateClientWithKey("not-a-real-key"))     // 401, logged by authentication
            .Append(api.CreateClientFor(OrderApiFactory.Operator)) // 403
            .ToArray();
        var logs = api.Services.GetFakeLogCollector();

        var responses = await Task.WhenAll(clients.Select(ProcessAsync));

        // The request line is written just after the response is sent.
        await WaitUntilAsync(() => RequestLines(logs).Count == clients.Length);
        var idsInResponses = responses.Select(CorrelationIdOf).Order();
        Assert.Equal(idsInResponses, RequestLines(logs).Select(CorrelationIdOf).Order());
        // Startup lines belong to no request, and may arrive while the first requests run.
        var requestLogs = logs.GetSnapshot().Where(line => line.Category != "Microsoft.Hosting.Lifetime");
        Assert.All(requestLogs, line => Assert.Contains(CorrelationIdOf(line), idsInResponses));

        // One successful order can be followed from start to end.
        var messages = logs.GetSnapshot()
            .Where(line => CorrelationIdOf(line) == CorrelationIdOf(responses[0]))
            .Select(line => line.Message).ToArray();
        Assert.Equal(3, messages.Length);
        Assert.Contains("started", messages[0]);
        Assert.Contains("completed", messages[1]);
        Assert.Contains("customer-1", messages[2]);
    }

    [Fact] // AC10
    public async Task Trace_level_shows_every_step_of_a_request_in_order()
    {
        await using var api = new OrderApiFactory
        {
            Settings = new() { ["Logging:LogLevel:OrderSimulator"] = "Trace" },
            OverrideServices = services => services.AddFakeLogging(),
        };
        var logs = api.Services.GetFakeLogCollector();

        var responses = await Task.WhenAll(OrderApiFactory.Customers.Select(user => ProcessAsync(api.CreateClientFor(user))));

        await WaitUntilAsync(() => RequestLines(logs).Count == responses.Length);
        string[] steps = ["Received", "AuthenticationScheme", "The current user is", "Order", "Chose", "Recorded", "Order", "Request"];
        foreach (var (user, response) in OrderApiFactory.Customers.Zip(responses))
        {
            var messages = logs.GetSnapshot()
                .Where(line => CorrelationIdOf(line) == CorrelationIdOf(response))
                .Select(line => line.Message).ToArray();
            Assert.Equal(steps.Length, messages.Length);
            Assert.All(steps.Zip(messages), pair => Assert.StartsWith(pair.First, pair.Second));
            Assert.Equal($"The current user is {user}", messages[2]);
        }
    }

    [Fact] // AC10
    public async Task Server_error_is_logged_once_with_the_exception_and_the_correlation_id()
    {
        await using var api = new OrderApiFactory
        {
            Random = new BrokenRandomGenerator(),
            OverrideServices = services => services.AddFakeLogging(),
        };

        var response = await ProcessAsync(api.CreateClientFor("customer-1"));

        var error = Assert.Single(api.Services.GetFakeLogCollector().GetSnapshot(), line => line.Level >= LogLevel.Error);
        Assert.IsType<InvalidOperationException>(error.Exception);
        Assert.Equal(CorrelationIdOf(response), CorrelationIdOf(error));
    }

    [Fact] // AC11
    public async Task Each_completed_order_is_measured_once()
    {
        // Long enough to tell seconds from milliseconds, although timers can fire up to 16 ms early.
        await using var api = new OrderApiFactory { Random = new FixedRandomGenerator(TimeSpan.FromMilliseconds(100)) };
        var meters = api.Services.GetRequiredService<IMeterFactory>();
        using var processed = new MetricCollector<long>(meters, "OrderSimulator", "orders.processed");
        using var duration = new MetricCollector<double>(meters, "OrderSimulator", "orders.processing.duration");

        await Task.WhenAll(OrderApiFactory.Customers.Select(user => ProcessAsync(api.CreateClientFor(user))));
        await ProcessAsync(api.CreateClient()); // rejected, so not measured

        var orders = OrderApiFactory.Customers.Length;
        Assert.Equal(orders, processed.GetMeasurementSnapshot().Sum(measurement => measurement.Value));
        Assert.Equal(orders, duration.GetMeasurementSnapshot().Count);
        Assert.All(duration.GetMeasurementSnapshot(), measurement => Assert.InRange(measurement.Value, 0.05, 5)); // seconds
    }

    private static Task<HttpResponseMessage> ProcessAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/orders/process", new { orderId = Guid.NewGuid() });

    private static Guid CorrelationIdOf(HttpResponseMessage response) =>
        Guid.Parse(Assert.Single(response.Headers.GetValues(CorrelationHeader)));

    private static Guid CorrelationIdOf(FakeLogRecord line) => line.Scopes
        .OfType<IEnumerable<KeyValuePair<string, object?>>>()
        .SelectMany(scope => scope)
        .Where(pair => pair.Key == "CorrelationId")
        .Select(pair => (Guid)pair.Value!)
        .SingleOrDefault();

    private static List<FakeLogRecord> RequestLines(FakeLogCollector logs) =>
        [.. logs.GetSnapshot().Where(line => line.Message.StartsWith("Request "))];

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 1000 && !condition(); i++)
        {
            await Task.Delay(5);
        }
    }

    private sealed class BrokenRandomGenerator : IRandomGenerator
    {
        public const string Secret = "internal detail";

        public TimeSpan NextProcessingDuration() => throw new InvalidOperationException(Secret);
    }
}
