namespace OrderSimulator.Core;

public sealed class OrderProcessor(
    RequestContext context,
    IRandomGenerator random,
    StatisticsCollector statistics,
    TimeProvider time)
{
    /// <summary>Cancelling throws before the order is recorded, so it is never counted.</summary>
    public async Task<OrderResult> ProcessAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        await Task.Delay(random.NextProcessingDuration(), time, cancellationToken);
        var elapsed = time.GetElapsedTime(started);

        statistics.Record(elapsed);

        return new OrderResult(orderId, context.CorrelationId, context.UserId, elapsed.TotalMilliseconds);
    }
}
