using System.Security.Claims;
using OrderSimulator.Core.Requests;

namespace OrderSimulator.RestApi.Authentication;

/// <summary>Runs right after authentication. The user ID comes only from the authenticated identity.</summary>
public sealed partial class RequestUserMiddleware(RequestDelegate next, ILogger<RequestUserMiddleware> logger)
{
    public Task InvokeAsync(HttpContext http, RequestContext context)
    {
        context.SetUser(http.User.FindFirstValue(ClaimNames.Subject));
        LogUser(context.UserId);
        return next(http);
    }

    #region Logs

    [LoggerMessage(LogLevel.Trace, "The current user is {UserId}")]
    private partial void LogUser(string? userId);

    #endregion
}
