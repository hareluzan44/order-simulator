namespace OrderSimulator.Core;

public sealed record OrderResult(
    Guid OrderId,
    Guid CorrelationId,
    string? ProcessedBy,
    double ProcessingTimeMs);
