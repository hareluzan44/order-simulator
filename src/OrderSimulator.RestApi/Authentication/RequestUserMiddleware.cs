using System.Security.Claims;
using OrderSimulator.Core.Requests;

namespace OrderSimulator.RestApi.Authentication;

/// <summary>Runs right after authentication. The user ID comes only from the authenticated identity.</summary>
public sealed class RequestUserMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext http, RequestContext context)
    {
        context.SetUser(http.User.FindFirstValue(ClaimNames.Subject));
        return next(http);
    }
}
