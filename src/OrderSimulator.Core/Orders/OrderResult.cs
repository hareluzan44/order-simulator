namespace OrderSimulator.Core.Orders;

public sealed record OrderResult(
    Guid OrderId,
    Guid CorrelationId,
    string? ProcessedBy,
    double ProcessingTimeMs);
