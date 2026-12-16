using Microsoft.AspNetCore.Authentication;

namespace OrderSimulator.RestApi.Authentication;

public sealed class ApiKeyOptions : AuthenticationSchemeOptions
{
    public List<ApiKeyEntry> Keys { get; set; } = [];
}

public sealed class ApiKeyEntry
{
    public required string UserId { get; set; }

    /// <summary>SHA-256 of the key, in hexadecimal. The key itself is never stored.</summary>
    public required string KeyHash { get; set; }

    public List<string> Scopes { get; set; } = [];
    public List<string> Roles { get; set; } = [];
}
