using OrderSimulator.Core.Requests;

namespace OrderSimulator.RestApi.Observability;

/// <summary>
/// Runs first, so every request can be traced, including rejected ones: creates the correlation ID,
/// returns it in a header, adds it to every log line and logs one line per request.
/// </summary>
public sealed partial class RequestTrackingMiddleware(
    RequestDelegate next,
    TimeProvider time,
    ILogger<RequestTrackingMiddleware> logger)
{
    private const string HeaderName = "X-Correlation-ID";
    private const int MaxUserAgentLength = 256;

    // RequestContext is a parameter here because the constructor runs once for the whole application.
    public async Task InvokeAsync(HttpContext http, RequestContext context)
    {
        var started = time.GetTimestamp();
        var correlationId = Guid.NewGuid(); // always ours: a client could reuse or forge one
        var userAgent = http.Request.Headers.UserAgent.ToString();
        context.Start(
            correlationId,
            time.GetUtcNow(),
            userAgent.Length > MaxUserAgentLength ? userAgent[..MaxUserAgentLength] : userAgent);

        // Set at the last moment, because error handling clears headers that were set earlier.
        http.Response.OnStarting(() =>
        {
            http.Response.Headers[HeaderName] = correlationId.ToString();
            return Task.CompletedTask;
        });

        using (logger.BeginScope("CorrelationId:{CorrelationId}", correlationId))
        {
            LogReceived(http.Request.Method, http.Request.Path);
            try
            {
                await next(http);
            }
            finally
            {
                LogRequest(http.Request.Method, http.Request.Path, http.Response.StatusCode,
                    time.GetElapsedTime(started).TotalMilliseconds, context.UserId, context.StartTime, context.UserAgent);
            }
        }
    }

    #region Logs

    [LoggerMessage(LogLevel.Trace, "Received {Method} {Path}")]
    private partial void LogReceived(string method, string path);

    [LoggerMessage(LogLevel.Information,
        "Request {Method} {Path} returned {StatusCode} in {ElapsedMs} ms for user {UserId} (started {StartTime:O}, agent {UserAgent})")]
    private partial void LogRequest(string method, string path, int statusCode, double elapsedMs,
        string? userId, DateTimeOffset startTime, string userAgent);

    #endregion
}
