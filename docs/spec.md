# Order Processing Simulator: spec and plan

## 1. Problem, assumptions and non-goals

A small ASP.NET Core (.NET 10) API that simulates processing orders and reports runtime statistics. The logic is trivial on purpose. What matters: isolated requests and correct shared state under load.

**Assumptions**

- Statistics cover one process since it started. A restart resets them.
- Only completed orders count. Cancelled and failed orders do not.
- The same `orderId` sent twice is two orders. There is no idempotency.
- Kestrel serves HTTPS itself, and there is no HTTP endpoint.

**Non-goals:** database, user management, login endpoint, external services, distributed state, full validation.

## 2. API contract

| Endpoint | Access | Success | Errors |
|---|---|---|---|
| `POST /api/orders/process` | claim `scope` = `orders:process` | 200 | 400, 401, 403, 429 |
| `GET /api/orders/stats` | role `operations` | 200 | 401, 403, 429 |
| `GET /health` | anonymous | 200 | none |

```text
POST request   { "orderId": "<guid>" }
POST response  { "orderId", "correlationId", "processedBy", "processingTimeMs" }
GET stats      { "totalProcessed", "averageProcessingMs", "lastProcessingMs": [newest first, 5 by default] }
```

Every response carries `X-Correlation-ID`. `orderId` is a GUID, so binding rejects malformed input and free text never reaches the logs. With no orders yet, the total and average are 0 and the list is empty.

## 3. Acceptance criteria

| # | Criterion | Verified by |
|---|---|---|
| AC1 | Parallel requests from different users each get their own `processedBy` and a unique `correlationId` | Integration |
| AC2 | N parallel successful requests make `totalProcessed` exactly N | Integration |
| AC3 | The average equals sum / count, and the last 5 are the 5 most recent, newest first | Unit |
| AC4 | Parallel writes lose no updates, and every snapshot read meanwhile is consistent | Unit |
| AC5 | Cancelling a request stops processing; the order is not counted | Integration |
| AC6 | A missing or unknown API key gets 401 on both order endpoints | Integration |
| AC7 | A valid key without the required scope or role gets 403. `operations` alone cannot process orders | Integration |
| AC8 | `/health` returns 200 without a key | Integration |
| AC9 | `X-Correlation-ID` is on success, 401, 403 and 500 responses, and a client-supplied value is ignored | Integration |
| AC10 | Every log line captured during a request carries that request's correlation ID | Integration |
| AC11 | Each completed order adds 1 to the counter and one value to the duration histogram | Integration |
| AC12 | AC1 fails with `RequestContext` as Singleton and passes as Scoped | Commits, integration |
| AC13 | Statistics match the number of successful responses under load | Load test |
| AC14 | The service answers over HTTPS and does not listen for HTTP | Manual check |
| AC15 | Swagger UI is available in Development and not in Production | Integration |
| AC16 | An API key entry without a user or a valid hash stops the service at startup | Integration |
| AC17 | A user over their rate limit gets 429 with `Retry-After`; other users are not affected | Integration |
| AC18 | A new processing range or number of recent orders applies without a restart; an invalid one is logged and ignored | Unit, manual check |
| AC19 | Logs (with the correlation ID), traces and metrics are exported when an OTLP endpoint is set | Integration |

## 4. Lifetime plan

| Service | Lifetime | Why | Why not the others |
|---|---|---|---|
| `RequestContext` | Scoped | One instance shared within a request | Singleton leaks identity. Transient gives each consumer an empty copy |
| `OrderProcessor` | Scoped | Depends on `RequestContext` | Singleton captures one context. Transient gains nothing |
| `StatisticsCollector` | Singleton | Holds application-wide state | Scoped and Transient lose the totals |
| `RandomGenerator` | Singleton | Stateless, over thread-safe `Random.Shared` | Others work, but allocate for nothing |

`RandomGenerator` is the tricky one: a Singleton holding its own `new Random()` looks fine but is not thread-safe, and parallel use can corrupt its state.

Two more come from the framework: `TimeProvider.System` is a Singleton (stateless and thread-safe), and ASP.NET Core registers our `ApiKeyHandler` as Transient, because it keeps state for one request.

`ValidateScopes` and `ValidateOnBuild` are enabled in every environment, not only Development. Middleware receives `RequestContext` through `InvokeAsync`, because its constructor runs once for the whole application.

## 5. Concurrency strategy

`RequestContext` is never shared, so only the statistics need synchronization. Everything is async, and the request's `CancellationToken` reaches `Task.Delay`.

- **Statistics:** one private `Lock` guards the count, the sum and a queue of recent durations. Inside are a few assignments: no I/O, logging or `await`. Reads copy a snapshot under the same lock.
- **The "no lock that makes all requests wait in line" rule:** we read this as "do not serialize the work". The delay runs outside the lock. The load test reports lock contention to check this.

## 6. Security design

Clients send an API key in the `X-API-Key` header. An ASP.NET Core `AuthenticationHandler` hashes it (SHA-256), compares it in constant time with the configured hashes, and creates `sub`, `scope` and `role` claims. A fast hash is enough because keys are long and random, unlike passwords.

There are two named policies, and a fallback policy closes new endpoints by default; `/health` opts out. Development settings hold hashes of demo keys, whose values are in the README so that one command runs the service. Other environments supply their own. With none configured, every key is rejected.

**Changing to JWT later:** only the handler knows about API keys. Policies, endpoints, `RequestContext` and `Core` see claims, and tests create users through one helper. To switch, replace the handler registration with `AddJwtBearer`, the test helper and the key settings.

| Threat | Response |
|---|---|
| Guessed or forged key | Long random keys, constant-time comparison (AC6) |
| Stolen key | Header only, over TLS. No expiry, so revoke by removing the hash and restarting |
| User lacks permission | Separate policies, least privilege (AC7) |
| Identity leaks across requests | Scoped `RequestContext` (AC1, AC12) |
| Forged identity, log or ID | Identity comes only from the key, JSON logs escape input, server creates the ID |
| Secrets or internals exposed | Keys stored as hashes and never logged, generic `ProblemDetails` |
| Flooding by a permitted user | Token bucket per user (AC17). Anonymous floods belong at the gateway |

## 7. Observability plan

- **Logs:** JSON console logs. The outermost middleware opens a scope with the correlation ID, so later log lines inherit it. To trace a request, filter the logs by its `X-Correlation-ID`. Events: order started, completed or cancelled, unhandled errors, plus one line per request with method, path, status, duration and user ID. At Trace level, off by default, every step of a request is logged.
- **Framework logs:** ASP.NET Core writes "Request starting" before any middleware runs, so it cannot carry our ID. We silence it and write our own request line.
- **Metrics:** meter `OrderSimulator`, with counter `orders.processed` and histogram `orders.processing.duration` in seconds. User and correlation IDs are never metric tags (too many time series).
- **Export:** logs, traces and metrics with OpenTelemetry over OTLP, off unless `OTEL_EXPORTER_OTLP_ENDPOINT` is set.

## 8. Key decisions and rejected alternatives

| Decision | Rejected | Why |
|---|---|---|
| API keys | JWT bearer | No token issuer to manage. Cost: own handler, no expiry |
| HTTPS only (Kestrel settings) | HTTP with redirect | The first request would expose the key |
| Framework authentication handler | Custom middleware | Works with policies, replaceable by JWT |
| Short lock for statistics | `Interlocked` per field | A snapshot could mix two states |
| Server-created correlation ID | Accepting the client's | Clients could reuse or forge IDs |
| `IOptionsMonitor` for settings that change at runtime | `IOptions`; `IOptionsSnapshot` | Never updates; Scoped, so a Singleton cannot use it |
| `IRandomGenerator` is the only interface | One interface per class | Only durations need replacing in tests |
| Swagger UI, Development only | No UI at all | Lets a reviewer try the API; not a product UI |
| Bug: `RequestContext` as Singleton | Singleton holding a Scoped service | Scope validation misses ours: it has no Scoped dependency |

**Structure:** `OrderSimulator.Core` holds the four services and their records. `OrderSimulator.RestApi` holds endpoints, authentication, middleware and the composition root. They are separate so that the compiler keeps HTTP out of the logic: `RestApi` references `Core`, never the reverse. A `Common` project was rejected, as its few types fit in `Core`. All tests are in `OrderSimulator.Tests`.

**Packages:** Core uses `Logging.Abstractions` and `Options`. RestApi uses `Swashbuckle.AspNetCore` (Swagger UI) and three `OpenTelemetry` packages (hosting, ASP.NET Core, OTLP exporter). Tests use xUnit, `Mvc.Testing` (in-memory server), `TimeProvider.Testing` (controls time) and `Diagnostics.Testing` (captures logs and metrics). The load test is a single C# file.

## 9. Plan

| Step | Assignment | Work | Done when |
|---|---|---|---|
| 1 | Part 0 | Commit this spec | First commit |
| 2 | Part 6 | Create the three projects, `/health`, HTTPS and scope validation | AC8, AC14 |
| 3 | Parts 1, 3 | `StatisticsCollector` and `RandomGenerator`, tests first | AC3, AC4 |
| 4 | Parts 1, 2 | Authentication, policies, `RequestContext`, `OrderProcessor`, endpoints and Swagger | AC2, AC5–AC7, AC15, AC16 |
| 5a, 5b | Part 4 | `RequestContext` as Singleton with a test that fails on purpose (5a), then the fix and analysis (5b) | AC1, AC12 |
| 6 | Part 5 | Correlation header, log scope, request log and metrics | AC9, AC10, AC11 |
| 7 | Parts 3, 5 | Load test: throughput, p50/p95, lock contention, statistics check | AC13 |
| 8 | Part 7 | README and self-review against the assignment | All answered |
| 9 | Optional | Rate limiting, runtime settings, OpenTelemetry export | AC17–AC19 |
