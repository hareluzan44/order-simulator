using Microsoft.AspNetCore.Hosting;
using OrderSimulator.RestApi.Authentication;
using OrderSimulator.Tests.Support;

namespace OrderSimulator.Tests.Authentication;

public class ApiKeySettingsTests
{
    private const string ValidHash = "9F86D081884C7D659A2FEAA0C55AD015A3BF4F1B2B0B822CD15D6C15B0F00A08";

    [Theory] // AC16
    [InlineData("alice", "not-hex", "Authentication:ApiKey:Keys:1:KeyHash")]
    [InlineData("alice", "ABCD", "Authentication:ApiKey:Keys:1:KeyHash")]
    [InlineData("alice", "", "Authentication:ApiKey:Keys:1:KeyHash")]
    [InlineData("", ValidHash, "Authentication:ApiKey:Keys:1:UserId")]
    public void Malformed_entry_is_rejected_and_the_message_names_the_setting(string userId, string keyHash, string setting)
    {
        var error = Assert.Throws<InvalidOperationException>(() => OptionsWith(userId, keyHash).Validate());

        Assert.Contains(setting, error.Message);
    }

    // Someone may paste the key itself where the hash belongs, and the message ends up in logs.
    [Fact] // AC16
    public void Error_message_does_not_repeat_the_configured_value()
    {
        var error = Assert.Throws<InvalidOperationException>(() => OptionsWith("alice", "my-secret-key").Validate());

        Assert.DoesNotContain("my-secret-key", error.Message);
    }

    // Any exception type: the service stops at once, and the test host may then report
    // that it is already disposed instead of the original error.
    [Fact] // AC16
    public async Task Service_does_not_start_with_a_malformed_entry()
    {
        await using var api = new OrderApiFactory();
        await using var broken = api.WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:ApiKey:Keys:0:KeyHash", "not-hex"));

        Assert.ThrowsAny<Exception>(() => broken.CreateClient());
    }

    private static ApiKeyOptions OptionsWith(string userId, string keyHash) => new()
    {
        Keys =
        [
            new ApiKeyEntry { UserId = "valid", KeyHash = ValidHash },
            new ApiKeyEntry { UserId = userId, KeyHash = keyHash },
        ],
    };
}
