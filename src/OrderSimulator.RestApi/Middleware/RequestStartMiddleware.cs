using OrderSimulator.Core;

namespace OrderSimulator.RestApi.Middleware;

/// <summary>Runs first, so every request has a correlation ID, including rejected ones.</summary>
public sealed class RequestStartMiddleware(RequestDelegate next, TimeProvider time)
{
    private const int MaxUserAgentLength = 256;

    // RequestContext is a parameter here because the constructor runs once for the whole application.
    public Task InvokeAsync(HttpContext http, RequestContext context)
    {
        var userAgent = http.Request.Headers.UserAgent.ToString();
        context.Start(
            Guid.NewGuid(),
            time.GetUtcNow(),
            userAgent.Length > MaxUserAgentLength ? userAgent[..MaxUserAgentLength] : userAgent);

        return next(http);
    }
}
