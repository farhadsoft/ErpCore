using Microsoft.AspNetCore.Authentication;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// What the session ticket carries. The OpenID Connect handler stores every token; only the refresh token and the expiry are read
/// again, and the rest would be sent by the browser on every request and readable by anyone who can read the cookie's contents.
/// </summary>
public sealed class SessionTicketTests
{
    [Fact]
    public void Keeping_the_refresh_token_drops_the_access_and_identity_tokens()
    {
        var properties = new AuthenticationProperties();
        properties.StoreTokens(
        [
            new AuthenticationToken { Name = "access_token", Value = "an-access-token" },
            new AuthenticationToken { Name = "id_token", Value = "an-identity-token" },
            new AuthenticationToken { Name = "refresh_token", Value = "a-refresh-token" },
            new AuthenticationToken { Name = "token_type", Value = "Bearer" },
            new AuthenticationToken { Name = "expires_at", Value = "2030-01-01T00:00:00.0000000+00:00" },
        ]);

        ErpCore.Api.Bff.BffTokenRefresher.KeepRefreshOnly(properties);

        Assert.Equal("a-refresh-token", properties.GetTokenValue("refresh_token"));
        Assert.Equal("2030-01-01T00:00:00.0000000+00:00", properties.GetTokenValue("expires_at"));
        Assert.Null(properties.GetTokenValue("access_token"));
        Assert.Null(properties.GetTokenValue("id_token"));
        Assert.Null(properties.GetTokenValue("token_type"));
    }
}
