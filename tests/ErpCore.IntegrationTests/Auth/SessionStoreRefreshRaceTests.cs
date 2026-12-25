using System.Net;
using System.Security.Claims;
using ErpCore.Api.Bff;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// Requests of one session around a refresh, in a forced order: none of them may present the redeemed token to a token server that
/// refuses it, because a refusal signs the user out and revokes the tokens the refresh got.
/// </summary>
public sealed partial class SessionStoreTests
{
    [Fact]
    public async Task A_request_that_read_the_session_before_a_refresh_was_written_joins_it_after_it_finished()
    {
        var (email, login) = await SignedInAsync();
        var cookie = LastCookie(login);
        var sessionId = SessionIdOf(cookie);
        var rowId = HostSessionCodec.Hash(sessionId);
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));
        var asReadBeforeTheRefresh = await TicketBytesAsync(rowId);

        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(cookie));
        var redemptions = _harness.TokenResponses.Count;
        var latest = _harness.HostRefreshToken();

        // The second request: what it read is the row from before the first one's write.
        await WriteTicketAsync(rowId, asReadBeforeTheRefresh);
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(cookie));

        Assert.Equal(redemptions, _harness.TokenResponses.Count);
        Assert.Single(await RowIdsAsync(email));
        Assert.Equal(latest, (await StoredTicketAsync(sessionId)).Properties.GetTokenValue("refresh_token"));
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(cookie));
    }

    [Fact]
    public async Task A_kept_refresh_answers_the_same_request_again_and_never_one_for_another_company()
    {
        var (_, login) = await SignedInAsync();
        var ticket = await StoredTicketAsync(SessionIdOf(LastCookie(login)));
        var token = ticket.Properties.GetTokenValue("refresh_token")!;
        var company = Guid.Parse(ticket.Principal.FindFirst(ErpClaims.TenantId)!.Value);
        var refresher = _harness.Factory.Services.GetRequiredService<BffTokenRefresher>();

        // A company switch sent twice: the second one gets the first one's answer.
        var first = await refresher.RefreshAsync(token, company, Ct);
        var again = await refresher.RefreshAsync(token, company, Ct);
        Assert.True(first.IsSuccess, first.Error?.Message);
        Assert.True(again.IsSuccess, again.Error?.Message);
        Assert.Equal(first.Value.RefreshToken, again.Value.RefreshToken);

        // Without a company it is another question: not answered from the switch's result, and the token is already spent.
        Assert.True((await refresher.RefreshAsync(token, tenantId: null, Ct)).IsFailure);
    }

    [Fact]
    public async Task The_new_token_is_stored_before_the_request_that_refreshed_goes_on()
    {
        var (_, login) = await SignedInAsync();
        var cookie = LastCookie(login);
        var sessionId = SessionIdOf(cookie);
        var spent = _harness.HostRefreshToken();
        _harness.Clock.Advance(TimeSpan.FromMinutes(20));
        string? stored = null;
        _duringRequest.Next = async () => stored = (await StoredTicketAsync(sessionId)).Properties.GetTokenValue("refresh_token");

        Assert.Equal(HttpStatusCode.OK, await StatusWithAsync(cookie));

        // However long the request then takes, or if it never answers, the next one reads the new token.
        Assert.NotNull(stored);
        Assert.NotEqual(spent, stored);
        Assert.Equal(_harness.HostRefreshToken(), stored);
    }

    /// <summary>
    /// Runs once inside the next <c>/bff/user</c> request: after the cookie and its refresh, before the request answers. The path
    /// matters: the token server authenticates too, in its own request of the same process, before the refresh is over.
    /// </summary>
    private sealed class DuringRequest : IClaimsTransformation
    {
        public Func<Task>? Next { get; set; }

        public async Task<ClaimsPrincipal> TransformAsync(ClaimsPrincipal principal)
        {
            if (Next is { } next && new HttpContextAccessor().HttpContext?.Request.Path == "/bff/user")
            {
                Next = null;
                await next();
            }

            return principal;
        }
    }
}
