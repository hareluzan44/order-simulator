using Microsoft.Extensions.Logging;
using OrderSimulator.Core.ProcessingTime;
using OrderSimulator.Core.Requests;
using OrderSimulator.Core.Statistics;

namespace OrderSimulator.Core.Orders;

public sealed partial class OrderProcessor(
    RequestContext context,
    IRandomGenerator random,
    StatisticsCollector statistics,
    TimeProvider time,
    ILogger<OrderProcessor> logger)
{
    /// <summary>Cancelling throws before the order is recorded, so it is never counted.</summary>
    public async Task<OrderResult> ProcessAsync(Guid orderId, CancellationToken cancellationToken)
    {
        LogStarted(orderId);
        var started = time.GetTimestamp();

        try
        {
            await Task.Delay(random.NextProcessingDuration(), time, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            LogCancelled(orderId);
            throw;
        }

        var elapsed = time.GetElapsedTime(started);
        statistics.Record(elapsed);
        LogCompleted(orderId, elapsed.TotalMilliseconds);

        return new OrderResult(orderId, context.CorrelationId, context.UserId, elapsed.TotalMilliseconds);
    }

    #region Logs

    [LoggerMessage(LogLevel.Information, "Order {OrderId} started")]
    private partial void LogStarted(Guid orderId);

    [LoggerMessage(LogLevel.Information, "Order {OrderId} completed in {ElapsedMs} ms")]
    private partial void LogCompleted(Guid orderId, double elapsedMs);

    [LoggerMessage(LogLevel.Information, "Order {OrderId} cancelled by the client")]
    private partial void LogCancelled(Guid orderId);

    #endregion
}
