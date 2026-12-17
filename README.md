# Order Processing Simulator

A small .NET 10 API that simulates processing orders. The point of it is correct dependency injection lifetimes, thread safety and identity under parallel requests.

- [Spec and plan](docs/spec.md): contract, acceptance criteria, lifetimes, security and decisions
- [The lifetime bug](docs/lifetime-bug.md): Part 4, with the failing test, the cause and the fix
- [Load test results](#load-test)

## Find your way around

Each folder holds one component, and the tests use the same folder names.

| Folder | Core (logic) | RestApi (HTTP) |
|---|---|---|
| `Orders` | Processing an order and its result | The two order endpoints |
| `Statistics` | Totals, recent durations and their settings | |
| `ProcessingTime` | The random delay and its settings | |
| `Requests` | `RequestContext`: data of one request | |
| `Authentication` | | API keys, policies and setting the current user |
| `RateLimiting` | | Limit per user |
| `Observability` | | Correlation ID, request log and OpenTelemetry |

## Run the service

```
dotnet run --project src/OrderSimulator.RestApi
```

It needs the .NET 10 SDK and listens on `https://localhost:7253`. If the certificate is not trusted yet, run `dotnet dev-certs https --trust` once.

To try the API in a browser, open `https://localhost:7253/swagger`, click **Authorize** and paste a demo key from below. Swagger is available only in Development.

## Run the tests

```
dotnet test
```

## Demo keys

These keys are public on purpose and work only in the Development environment. Send one in the `X-API-Key` header.

| User | May | Key |
|---|---|---|
| alice | process orders | `demo-alice-ce86c291fc1bf808991f05a2c2129ded7b58546a23ccb473378dc264f6f62df9` |
| bob | process orders | `demo-bob-7ed563207589582a9bd7bcbbac8c8c6ecc517d23bc427f6cf979b45a2540b184` |
| omar | view statistics | `demo-omar-ca2652ac2f7543c15ac7b785ac7f09f079bf239c60de8b5b6a04117a86abc038` |

PowerShell example:

```powershell
Invoke-RestMethod https://localhost:7253/api/orders/process -Method Post -ContentType application/json -Headers @{ 'X-API-Key' = '<key>' } -Body '{ "orderId": "3f2b8c1e-5d4a-4e7b-9c10-8a6f2d1b7e55" }'
Invoke-RestMethod https://localhost:7253/api/orders/stats -Headers @{ 'X-API-Key' = '<key>' }
```

## Follow one request in the logs

Every response has an `X-Correlation-ID` header, and every log line of that request carries the same ID. Filter the logs by it to see the whole flow.

For more detail, change `"OrderSimulator": "Information"` to `"Trace"` under `Logging:LogLevel` in `src/OrderSimulator.RestApi/appsettings.json`. It works without a restart, and an order then shows every step:

```text
Trace        Received POST /api/orders/process
Debug        AuthenticationScheme: ApiKey was successfully authenticated.
Trace        The current user is alice
Information  Order bbe88487-... started
Trace        Chose 167 ms from the range 50-250 ms
Trace        Recorded 156.4789 ms, 2 orders in total
Information  Order bbe88487-... completed in 156.4789 ms
Information  Request POST /api/orders/process returned 200 in 169.5169 ms for user alice (...)
```

In the load test, Trace did not change the throughput, but wrote about 2.5 times more log data. Use it to investigate a problem, then switch it back.

## Optional features

**Rate limiting per user.** Each user can send 100 requests at once, refilled at 50 per second. Over that, they get 429 with a `Retry-After` header, and other users are not affected. The limits are in `appsettings.json` under `RateLimiting`.

**Settings that change at runtime.** Edit `src/OrderSimulator.RestApi/appsettings.json` while the service runs, and the change applies within seconds. `Processing` is the range of the simulated processing time. `Statistics:RecentCapacity` is how many recent durations `/stats` shows: 5 by default, from 1 to 100. An invalid value is logged and ignored, so the last valid one stays in use. A file that cannot be read, such as broken JSON, is also ignored, but without a log line. At startup, an invalid value stops the service.

**OpenTelemetry export.** Logs, traces and metrics are sent to a monitoring system when its address is set:

```powershell
$env:OTEL_EXPORTER_OTLP_ENDPOINT = "http://localhost:4317"
dotnet run --project src/OrderSimulator.RestApi
```

The exported logs carry the correlation ID, and also user IDs and user agents, so send them only to a system that may hold that data. The console logs stay on.

To see the data without Docker, start the Aspire dashboard first in another terminal, then open `http://localhost:18888`:

```powershell
dotnet tool install -g Aspire.Cli
aspire dashboard run --allow-anonymous
```

`--allow-anonymous` turns off the login, so use it only on your own computer.

## Questions

### Why is RequestContext not a Singleton?

It holds one request's user and correlation ID. As a Singleton, all requests would share one object, and the last one to write would win: Alice's order would be recorded under Bob. It is Scoped, so every request gets its own.

### When is a Singleton dangerous?

- When it holds data that belongs to one request or user.
- When it holds shared state that is not thread-safe. `StatisticsCollector` needs its lock for this reason, and a Singleton with its own `new Random()` would be a bug.
- When it depends on a Scoped service, which then lives as long as the Singleton and is shared by everyone.

Scope validation catches only the last one.

### When is a Transient wasteful?

When the object has no state of its own, or is expensive to create, because each use creates a new one for no benefit. `RandomGenerator` would be correct as Transient, but only adds allocations. None of our four services needs to be Transient. The framework registers the authentication handler as one, because it keeps state for a single request.

### What bug surprised you most?

A test that passed when it should have failed. "Parallel writes lose no updates" was green against a version of `StatisticsCollector` **without any lock**. `Parallel.For` finished such short work before the threads really overlapped. With dedicated threads released together, the same broken version lost more than 370,000 of 800,000 orders.

The lesson: a concurrency test proves nothing until you have seen it fail. After that, the important tests were also run against deliberately broken code.

### What would break with three instances behind a load balancer?

- **Statistics would be wrong.** Each instance counts only its own orders, so `/stats` would change depending on which one answers, and the "last 5" would be one instance's last 5. Fixing it needs shared storage, or totals calculated by the monitoring system.
- **Restarts and deployments** would reset one instance's numbers while the others keep theirs.
- **Rate limits** would be three times higher, because each instance has its own buckets.
- **Changed settings and removing a stolen key** would have to reach all three instances.
- **The listening address** is `localhost`, so it would need to change, along with a real certificate.

Request isolation, authentication and correlation IDs would keep working, because they use nothing shared between requests. The metrics would too, because monitoring systems can add up instances.

### Where did you disagree with an AI suggestion, or with this assignment?

- **AI suggestion: JWT.** The AI recommended JWT bearer tokens. I chose API keys, because with no identity provider and no user management, JWT was more than this task needs. I did ask for an easy way to change later: only the authentication handler knows about API keys, and everything after it uses claims.
- **The assignment: "no lock that makes all requests wait in line".** We do use a lock. We read the rule as "do not serialize the work", and not as "no locks". Separate atomic counters would be safe one by one, but a reader could see a new count with an old sum. The load test supports this: about 3,000 orders/s with our lock, and 6 orders/s with one lock around the whole order.
- **The assignment: no UI.** Swagger is included, in Development only, as a tool for trying the API.

### What did you deliberately not build, and why?

- **A `Common` project:** considered and dropped. Its few types fit in `Core`.
- **Interfaces for every class, MediatR, repositories:** nothing here needs them.
- **Duplicate detection for orders:** it needs storage, which is out of scope.

- **Rate limiting before authentication:** a flood of anonymous requests should be stopped by the gateway in front of the service.

Next, in this order: expiry dates for keys, and statistics shared between instances.

## Load test

Start the service in Release mode with the rate limit raised, because two users send all the orders. Then run the load test in a second terminal:

```
dotnet run -c Release --project src/OrderSimulator.RestApi -- --RateLimiting:TokenLimit=1000000 --RateLimiting:TokensPerPeriod=1000000
dotnet run -c Release loadtest/LoadTest.cs
```

Each level runs for 10 seconds after a 2-second warm-up. Every order waits 50–250 ms on purpose, so "overhead" is the response time minus that wait.

| Parallel requests | Orders | Errors | Orders/s | p50 | p95 | Overhead p50 | Overhead p95 | Statistics | Users |
|---|---|---|---|---|---|---|---|---|---|
| 50 | 3146 | 0 | 307 | 165 ms | 250 ms | 2.1 ms | 4.3 ms | correct | correct |
| 200 | 12442 | 0 | 1214 | 164 ms | 251 ms | 4.4 ms | 8.1 ms | correct | correct |
| 500 | 30351 | 0 | 2965 | 166 ms | 256 ms | 6.0 ms | 16.4 ms | correct | correct |

- **Requests do not wait in line.** 10 times more parallel requests give about 10 times the throughput, with almost the same p50.
- **Statistics** means the total grew by exactly the number of successful responses, and the average matches the durations the clients received.
- **Users** means every response named the user who sent it and had a unique correlation ID.
- **The statistics lock is not a bottleneck.** In the worst case, with 4 threads doing nothing but recording, it handled 31 million records per second and 0.02% of them had to wait. This is measured inside the load test, not in the running service.

Before rate limiting was added, the load test was also run against deliberately broken versions:

| Broken version | Result |
|---|---|
| `RequestContext` as Singleton | Users mixed up at every level |
| No lock in `StatisticsCollector` | Statistics wrong at every level |
| One lock around the whole order | 6 orders/s |

**Limits:** one run on one computer (Intel i3-8100, 4 cores, Windows 10), with the load test and the service sharing the processor. The numbers show how the service behaves, not its maximum. 500 parallel requests is the highest level tested.

## How AI tools were used

The project was built with Claude Code, an AI coding agent. It drafted the spec, code, tests and documents in small steps. I approved the spec and each step, and made decisions along the way, such as API keys, HTTPS in Kestrel, separate projects and Swagger.

AI-written tests were not trusted just because they passed. They were checked against deliberately broken code, which exposed a test that proved nothing and one that could hang forever. Running the whole suite repeatedly also exposed several that failed at random.
