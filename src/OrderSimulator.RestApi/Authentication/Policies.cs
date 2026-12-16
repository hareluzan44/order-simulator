using Microsoft.AspNetCore.Authorization;

namespace OrderSimulator.RestApi.Authentication;

public static class Policies
{
    public const string ProcessOrders = "ProcessOrders";
    public const string ViewStatistics = "ViewStatistics";

    public static void Configure(AuthorizationOptions options)
    {
        options.AddPolicy(ProcessOrders, policy => policy
            .RequireAuthenticatedUser()
            .RequireClaim(ClaimNames.Scope, "orders:process"));

        options.AddPolicy(ViewStatistics, policy => policy
            .RequireAuthenticatedUser()
            .RequireClaim(ClaimNames.Role, "operations"));

        // Anything without its own rule requires a valid key, so a new endpoint is closed by default.
        options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
    }
}
