#:project ../src/OrderSimulator.Core/OrderSimulator.Core.csproj
#:property PublishAot=false

// Start the service first, with the rate limit raised (see the README).
// Then run: dotnet run -c Release loadtest/LoadTest.cs [url]
// Nothing else may send orders meanwhile, or the statistics check fails.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OrderSimulator.Core.Statistics;

// Public demo keys from the README. They work only in Development.
(string Name, string Key)[] users =
[
    ("alice", "demo-alice-ce86c291fc1bf808991f05a2c2129ded7b58546a23ccb473378dc264f6f62df9"),
    ("bob", "demo-bob-7ed563207589582a9bd7bcbbac8c8c6ecc517d23bc427f6cf979b45a2540b184"),
];
const string operationsKey = "demo-omar-ca2652ac2f7543c15ac7b785ac7f09f079bf239c60de8b5b6a04117a86abc038";

using var client = new HttpClient { BaseAddress = new Uri(args.FirstOrDefault() ?? "https://localhost:7253") };
var correct = true;

Console.WriteLine("| Parallel requests | Orders | Errors | Orders/s | p50 | p95 | Overhead p50 | Overhead p95 | Statistics | Users |");
Console.WriteLine("|---|---|---|---|---|---|---|---|---|---|");
foreach (var parallel in new[] { 50, 200, 500 })
{
    await RunAsync(parallel, TimeSpan.FromSeconds(2)); // warm-up: connections and JIT
    var before = await GetStatisticsAsync();
    var (orders, errors, elapsed) = await RunAsync(parallel, TimeSpan.FromSeconds(10));
    var after = await GetStatisticsAsync();

    // Every successful response is counted exactly once, with the duration the client was told.
    var expectedSum = before.Total * before.Average + orders.Sum(order => order.ProcessingMs);
    var statisticsCorrect = after.Total == before.Total + orders.Count
        && Math.Abs(after.Average - expectedSum / after.Total) < 0.001;
    var usersCorrect = orders.All(order => order.ProcessedBy == order.SentBy)
        && orders.DistinctBy(order => order.CorrelationId).Count() == orders.Count;
    correct &= errors == 0 && statisticsCorrect && usersCorrect;

    var latency = orders.Select(order => order.LatencyMs).Order().ToArray();
    var overhead = orders.Select(order => order.LatencyMs - order.ProcessingMs).Order().ToArray();
    Console.WriteLine($"| {parallel} | {orders.Count} | {errors} | {orders.Count / elapsed.TotalSeconds:F0} "
        + $"| {Percentile(latency, 50):F0} ms | {Percentile(latency, 95):F0} ms "
        + $"| {Percentile(overhead, 50):F1} ms | {Percentile(overhead, 95):F1} ms "
        + $"| {(statisticsCorrect ? "correct" : "WRONG")} | {(usersCorrect ? "correct" : "MIXED UP")} |");
}

MeasureLock();
return correct ? 0 : 1;

// Each worker sends its next order as soon as the previous one is answered.
async Task<(List<Order> Orders, int Errors, TimeSpan Elapsed)> RunAsync(int parallel, TimeSpan duration)
{
    var orders = new ConcurrentBag<Order>();
    var errors = 0;
    var clock = Stopwatch.StartNew();

    await Task.WhenAll(Enumerable.Range(0, parallel).Select(async worker =>
    {
        var user = users[worker % users.Length];
        while (clock.Elapsed < duration)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/orders/process")
            {
                Content = JsonContent.Create(new JsonObject { ["orderId"] = Guid.NewGuid() }),
                Headers = { { "X-API-Key", user.Key } },
            };
            var started = Stopwatch.GetTimestamp();
            using var response = await client.SendAsync(request);
            var latency = Stopwatch.GetElapsedTime(started);
            if (!response.IsSuccessStatusCode)
            {
                Interlocked.Increment(ref errors);
                continue;
            }

            var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
            orders.Add(new Order(user.Name, (string)body["processedBy"]!, (Guid)body["correlationId"]!,
                latency.TotalMilliseconds, (double)body["processingTimeMs"]!));
        }
    }));

    return ([.. orders], errors, clock.Elapsed);
}

async Task<(long Total, double Average)> GetStatisticsAsync()
{
    using var request = new HttpRequestMessage(HttpMethod.Get, "/api/orders/stats") { Headers = { { "X-API-Key", operationsKey } } };
    using var response = (await client.SendAsync(request)).EnsureSuccessStatusCode();
    var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    return ((long)body["totalProcessed"]!, (double)body["averageProcessingMs"]!);
}

// The worst case for the statistics lock: threads that do nothing except record.
static void MeasureLock()
{
    const int recordsPerThread = 1_000_000;
    var statistics = new StatisticsCollector(
        new SimpleMeterFactory(), new DefaultOptions(), NullLogger<StatisticsCollector>.Instance);
    var contentionsBefore = Monitor.LockContentionCount;
    var clock = Stopwatch.StartNew();

    var threads = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => new Thread(() =>
    {
        for (var i = 0; i < recordsPerThread; i++) statistics.Record(TimeSpan.FromMilliseconds(100));
    })).ToList();
    threads.ForEach(thread => thread.Start());
    threads.ForEach(thread => thread.Join());

    var records = statistics.GetSnapshot().TotalProcessed;
    Console.WriteLine();
    Console.WriteLine($"Lock, worst case: {threads.Count} threads, {records / clock.Elapsed.TotalSeconds / 1e6:F1} million records/s, "
        + $"{(double)(Monitor.LockContentionCount - contentionsBefore) / records:P2} of records had to wait.");
}

static double Percentile(double[] sorted, int percent) =>
    sorted.Length == 0 ? double.NaN : sorted[(int)Math.Ceiling(sorted.Length * percent / 100.0) - 1];

sealed record Order(string SentBy, string ProcessedBy, Guid CorrelationId, double LatencyMs, double ProcessingMs);

sealed class DefaultOptions : IOptionsMonitor<StatisticsOptions>
{
    public StatisticsOptions CurrentValue { get; } = new();
    public StatisticsOptions Get(string? name) => CurrentValue;
    public IDisposable? OnChange(Action<StatisticsOptions, string?> listener) => null;
}

sealed class SimpleMeterFactory : IMeterFactory
{
    public Meter Create(MeterOptions options) => new(options);
    public void Dispose() { }
}
