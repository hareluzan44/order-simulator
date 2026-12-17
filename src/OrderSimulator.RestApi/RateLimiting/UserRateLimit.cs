using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using OrderSimulator.RestApi.Authentication;

namespace OrderSimulator.RestApi.RateLimiting;

/// <summary>
/// Each user has a bucket of tokens. A request takes one, and the bucket refills at a steady rate,
/// so short bursts are fine and one user cannot use up the service.
/// </summary>
public static class UserRateLimit
{
    public const string PolicyName = "PerUser";

    public static void AddUserRateLimit(this IServiceCollection services)
    {
        services.AddOptions<TokenBucketRateLimiterOptions>()
            .BindConfiguration("RateLimiting")
            .Validate(bucket => bucket is { TokenLimit: > 0, TokensPerPeriod: > 0 } && bucket.ReplenishmentPeriod > TimeSpan.Zero,
                "RateLimiting: TokenLimit, TokensPerPeriod and ReplenishmentPeriod must be greater than zero.")
            .ValidateOnStart();

        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<TokenBucketRateLimiterOptions>>((limiter, bucket) =>
        {
            limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiter.OnRejected = AddRetryAfter;

            // Runs after authorization, so the user is known and rejected callers take no tokens.
            limiter.AddPolicy(PolicyName, http => RateLimitPartition.GetTokenBucketLimiter(
                http.User.FindFirstValue(ClaimNames.Subject) ?? "", _ => bucket.Value));
        });
    }

    private static ValueTask AddRetryAfter(OnRejectedContext context, CancellationToken cancellationToken)
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers[HeaderNames.RetryAfter] =
                Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
        }

        return ValueTask.CompletedTask;
    }
}
