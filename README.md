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
