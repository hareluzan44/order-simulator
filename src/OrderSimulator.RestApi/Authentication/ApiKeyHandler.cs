using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace OrderSimulator.RestApi.Authentication;

/// <summary>
/// Turns a valid API key into claims. The rest of the service sees only the claims,
/// so this class can be replaced by AddJwtBearer.
/// </summary>
public sealed class ApiKeyHandler(
    IOptionsMonitor<ApiKeyOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder) : AuthenticationHandler<ApiKeyOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string HeaderName = "X-API-Key";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var key))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString()));
        var entry = Options.Keys.Find(candidate =>
            CryptographicOperations.FixedTimeEquals(hash, Convert.FromHexString(candidate.KeyHash)));

        return Task.FromResult(entry is null
            ? AuthenticateResult.Fail("Unknown API key.")
            : AuthenticateResult.Success(CreateTicket(entry)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers[HeaderNames.WWWAuthenticate] = SchemeName;
        return base.HandleChallengeAsync(properties);
    }

    private static AuthenticationTicket CreateTicket(ApiKeyEntry entry)
    {
        Claim[] claims =
        [
            new(ClaimNames.Subject, entry.UserId),
            .. entry.Scopes.Select(scope => new Claim(ClaimNames.Scope, scope)),
            .. entry.Roles.Select(role => new Claim(ClaimNames.Role, role)),
        ];
        var identity = new ClaimsIdentity(claims, SchemeName, ClaimNames.Subject, ClaimNames.Role);
        return new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
    }
}
