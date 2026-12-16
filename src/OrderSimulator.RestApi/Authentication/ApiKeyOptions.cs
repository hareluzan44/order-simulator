using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;

namespace OrderSimulator.RestApi.Authentication;

public sealed class ApiKeyOptions : AuthenticationSchemeOptions
{
    public const string Section = "Authentication:ApiKey";

    public List<ApiKeyEntry> Keys { get; set; } = [];

    /// <summary>
    /// Called at startup. Otherwise one malformed entry would fail requests from other users too.
    /// </summary>
    public override void Validate()
    {
        base.Validate();

        for (var i = 0; i < Keys.Count; i++)
        {
            var entry = $"{Section}:Keys:{i}";
            if (string.IsNullOrWhiteSpace(Keys[i].UserId))
            {
                throw new InvalidOperationException($"{entry}:UserId is missing.");
            }

            // The value is left out on purpose: it could be a real key pasted by mistake.
            if (!IsSha256Hex(Keys[i].KeyHash))
            {
                throw new InvalidOperationException(
                    $"{entry}:KeyHash must be a SHA-256 hash of {SHA256.HashSizeInBytes * 2} hexadecimal characters.");
            }
        }
    }

    private static bool IsSha256Hex(string? value) =>
        value?.Length == SHA256.HashSizeInBytes * 2 && value.All(char.IsAsciiHexDigit);
}

public sealed class ApiKeyEntry
{
    public required string UserId { get; set; }

    /// <summary>SHA-256 of the key, in hexadecimal. The key itself is never stored.</summary>
    public required string KeyHash { get; set; }

    public List<string> Scopes { get; set; } = [];
    public List<string> Roles { get; set; } = [];
}
