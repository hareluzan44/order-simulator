# Order Processing Simulator: spec and plan

## 1. Problem, assumptions and non-goals

A small ASP.NET Core (.NET 10) API that simulates processing orders and reports runtime statistics. The business logic is trivial on purpose. What matters is that per-request state stays isolated, shared state stays correct under parallel load, and identity never crosses between requests.

**Assumptions**

- Statistics cover one process since it started. A restart resets them.
- Only completed orders count. Cancelled and failed orders do not.
- The same `orderId` sent twice is two orders. There is no idempotency.
- Kestrel serves HTTPS itself, and there is no HTTP endpoint.

**Non-goals:** database, user management, login endpoint, external services, distributed state, full validation, rate limiting, OpenTelemetry export.

## 2. API contract

| Endpoint | Access | Success | Errors |
|---|---|---|---|
| `POST /api/orders/process` | claim `scope` = `orders:process` | 200 | 400, 401, 403 |
| `GET /api/orders/stats` | role `operations` | 200 | 401, 403 |
| `GET /health` | anonymous | 200 | none |

```text
POST request   { "orderId": "<guid>" }
POST response  { "orderId", "correlationId", "processedBy", "processingTimeMs" }
GET stats      { "totalProcessed", "averageProcessingMs", "lastProcessingMs": [newest first, up to 5] }
```

Every response carries `X-Correlation-ID`. `orderId` is a GUID so that malformed input is rejected by model binding and free text never reaches the logs. With no orders yet, the total and average are 0 and the list is empty.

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
| AC12 | AC1 fails with `RequestContext` as Singleton and passes as Scoped | Commits 5a, 5b |
| AC13 | Statistics match the number of successful responses under load | Load test |
| AC14 | The service answers over HTTPS and does not listen for HTTP | Manual check |
| AC15 | Swagger UI is available in Development and not in Production | Integration |

## 4. Lifetime plan

| Service | Lifetime | Why | Why not the others |
|---|---|---|---|
| `RequestContext` | Scoped | One instance shared within a request | Singleton leaks identity. Transient gives each consumer an empty copy |
| `OrderProcessor` | Scoped | Depends on `RequestContext` | Singleton captures one context. Transient gains nothing |
| `StatisticsCollector` | Singleton | Holds application-wide state | Scoped and Transient lose the totals |
| `RandomGenerator` | Singleton | Stateless, over thread-safe `Random.Shared` | Others work, but allocate for nothing |

`RandomGenerator` is the tricky one: a Singleton holding its own `new Random()` looks fine but is not thread-safe, and parallel use can corrupt its state.

`ValidateScopes` and `ValidateOnBuild` are enabled in every environment, not only Development. Middleware receives `RequestContext` through `InvokeAsync`, because its constructor runs once for the whole application.

## 5. Concurrency strategy

- **Per request:** `RequestContext` is never shared, so it needs no synchronization.
- **Statistics:** one private `Lock` guards the count, the sum and a 5-slot ring buffer. The critical section is a few assignments, with no I/O, logging or `await`. Reads copy a snapshot under the same lock.
- **The "no lock that makes all requests wait in line" rule:** we read this as "do not serialize the work". The delay runs outside the lock, so orders still process in parallel. The load test reports lock contention to check this.
- **Async:** async end to end, with the request's `CancellationToken` passed to `Task.Delay`.

## 6. Security design

Clients send an API key in the `X-API-Key` header. A small ASP.NET Core `AuthenticationHandler` hashes it (SHA-256), compares it in constant time with the configured hashes, and creates an identity with `sub`, `scope` and `role` claims. A fast hash is enough because keys are long random values, not passwords.

There are two named policies, and a fallback policy requires authentication, so a new endpoint is closed by default. `/health` opts out explicitly. Configuration holds each key's hash, user, scopes and roles. Development settings hold hashes of demo keys, whose values are in the README so that one command runs the service. Other environments supply their own. With none configured, every key is rejected.

**Changing to JWT later:** only the handler knows about API keys. Policies, endpoints, `RequestContext` and `Core` see claims, and tests create users through one helper. To switch, replace the handler registration with `AddJwtBearer` (same claim names), the test helper and the key settings. ASP.NET Core authentication schemes already provide this boundary, so we add no abstraction.

| Threat | Response |
|---|---|
| Guessed or forged key | Long random keys, constant-time comparison (AC6) |
| Stolen key | Header only, over TLS. No expiry, so revoke by removing the hash and restarting |
| User lacks permission | Separate policies, least privilege (AC7) |
| Identity leaks across requests | Scoped `RequestContext` (AC1, AC12) |
| Client-claimed identity | Identity comes only from the authenticated key |
| Log or ID forging | JSON logs escape input, server creates the ID |
| Secrets or internals exposed | Keys stored as hashes and never logged, generic `ProblemDetails` |
| Flooding by a permitted user | Accepted risk. Per-user rate limiting is the first next step |

## 7. Observability plan

- **Logs:** JSON console logs. The outermost middleware opens a scope with the correlation ID, so later log lines inherit it. Events: order started, completed or cancelled, unhandled errors, plus one line per request with method, path, status, duration and user ID.
- **Framework logs:** ASP.NET Core writes "Request starting" before any middleware runs, so it cannot carry our ID. We silence it and use our own request line. Authentication logs stay on.
- **Metrics:** meter `OrderSimulator`, with counter `orders.processed` and histogram `orders.processing.duration` in seconds. User and correlation IDs are never metric tags (too many time series).
- **Tracing one request:** take `X-Correlation-ID` from the response and filter the logs by it.

## 8. Key decisions and rejected alternatives

| Decision | Rejected | Why |
|---|---|---|
| API keys | JWT bearer | No token issuer to manage. Cost: own handler, no expiry |
| HTTPS only (Kestrel settings) | HTTP with redirect | By then the key was already sent unencrypted |
| Framework authentication handler | Custom middleware | Works with policies, replaceable by JWT |
| Short lock for statistics | `Interlocked` per field | A snapshot could mix two states |
| `StatisticsCollector` also records metrics | Separate metrics service | One call per order, so they cannot drift |
| Server-created correlation ID | Accepting the client's | Clients could reuse or forge IDs |
| `IRandomGenerator` is the only interface | One interface per class | Only durations need replacing in tests |
| Minimal APIs | Controllers | Three endpoints |
| Swagger UI, Development only | No UI at all | A reviewer can try the API in a browser. It is a tool, not a product UI |
| Bug: `RequestContext` as Singleton | Singleton holding a Scoped service | Scope validation misses ours: it has no Scoped dependency |

**Structure:** `RestApi` references `Core`, never the reverse. A third `Common` project was rejected: its few shared types fit in `Core`. All tests are in `OrderSimulator.Tests`.

| Project | Contains | Why it is separate |
|---|---|---|
| `OrderSimulator.Core` | The four services, result and statistics records | The compiler keeps HTTP and authentication out of the logic |
| `OrderSimulator.RestApi` | Endpoints, authentication, middleware, `Program.cs` | The only web project, and the composition root |

**Packages:** `Logging.Abstractions` (Core, for `ILogger`). RestApi uses `Swashbuckle.AspNetCore` (Swagger UI). Tests use xUnit, `Mvc.Testing` (in-memory server), `TimeProvider.Testing` (controls the delay, so tests do not depend on timing) and `Diagnostics.Testing` (captures logs and metrics). The load test is a single C# file run with `dotnet run`.

## 9. Plan

Each step ends with passing tests and its own commit, except 5a, which fails on purpose.

| Step | Assignment | Work | Done when |
|---|---|---|---|
| 1 | Part 0 | Commit this spec | First commit |
| 2 | Part 6 | Create the three projects, `/health`, HTTPS and scope validation | AC8, AC14 |
| 3 | Parts 1, 3 | `StatisticsCollector` and `RandomGenerator`, tests first | AC3, AC4 |
| 4 | Parts 1, 2 | Authentication, policies, `RequestContext`, `OrderProcessor`, endpoints and Swagger | AC2, AC5, AC6, AC7, AC15 |
| 5a | Part 4 | Register `RequestContext` as Singleton and add the isolation test | AC1 fails |
| 5b | Part 4 | Change it to Scoped and write the bug analysis | AC1, AC12 |
| 6 | Part 5 | Correlation header, log scope, request log and metrics | AC9, AC10, AC11 |
| 7 | Parts 3, 5 | Load test: throughput, p50/p95, lock contention, statistics check | AC13 |
| 8 | Part 7 | README and self-review against the assignment | All answered |
