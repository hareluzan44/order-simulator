# Order Processing Simulator

A small .NET 10 API for exploring dependency injection lifetimes. See the [spec and plan](docs/spec.md).

## Run the service

```
dotnet run --project src/OrderSimulator.RestApi
```

It listens on `https://localhost:7253`. If the certificate is not trusted yet, run `dotnet dev-certs https --trust` once.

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

## Load test

Start the service in Release mode, then run the load test in a second terminal:

```
dotnet run -c Release --project src/OrderSimulator.RestApi
dotnet run -c Release loadtest/LoadTest.cs
```

Each level runs for 10 seconds after a 2-second warm-up. Every order waits 50–250 ms on purpose, so "overhead" is the response time minus that wait.

| Parallel requests | Orders | Errors | Orders/s | p50 | p95 | Overhead p50 | Overhead p95 | Statistics | Users |
|---|---|---|---|---|---|---|---|---|---|
| 50 | 3168 | 0 | 310 | 157 ms | 249 ms | 1.5 ms | 3.9 ms | correct | correct |
| 200 | 12643 | 0 | 1236 | 159 ms | 249 ms | 4.2 ms | 8.9 ms | correct | correct |
| 500 | 31294 | 0 | 3052 | 161 ms | 252 ms | 5.4 ms | 15.0 ms | correct | correct |

- **Requests do not wait in line.** 10 times more parallel requests give about 10 times the throughput, with almost the same p50.
- **Statistics** means the total grew by exactly the number of successful responses, and the average matches the durations the clients received.
- **Users** means every response named the user who sent it and had a unique correlation ID.
- **The statistics lock is not a bottleneck.** In the worst case, with 4 threads doing nothing but recording, it handled 27 million records per second and 0.03% of them had to wait. This is measured inside the load test, not in the running service.

The load test was also run against deliberately broken versions:

| Broken version | Result |
|---|---|
| `RequestContext` as Singleton | Users mixed up at every level |
| No lock in `StatisticsCollector` | Statistics wrong at every level |
| One lock around the whole order | 6 orders/s |

**Limits:** one run on one computer (Intel i3-8100, 4 cores, Windows 10), with the load test and the service sharing the processor. The numbers show how the service behaves, not its maximum. 500 parallel requests is the highest level tested.
