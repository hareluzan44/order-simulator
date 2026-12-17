using OrderSimulator.Core.Orders;
using OrderSimulator.Core.Statistics;
using OrderSimulator.RestApi.Authentication;
using OrderSimulator.RestApi.RateLimiting;

namespace OrderSimulator.RestApi.Orders;

public static class OrderEndpoints
{
    public static void MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup("/api/orders").RequireRateLimiting(UserRateLimit.PolicyName);

        // ASP.NET Core binds the CancellationToken to the request being aborted.
        orders.MapPost("/process", (ProcessOrderRequest request, OrderProcessor processor, CancellationToken cancellationToken) =>
                processor.ProcessAsync(request.OrderId, cancellationToken))
            .RequireAuthorization(Policies.ProcessOrders);

        orders.MapGet("/stats", (StatisticsCollector statistics) => statistics.GetSnapshot())
            .RequireAuthorization(Policies.ViewStatistics);
    }
}

/// <summary>"required" makes a missing orderId a 400 instead of an empty GUID.</summary>
public sealed record ProcessOrderRequest
{
    public required Guid OrderId { get; init; }
}
