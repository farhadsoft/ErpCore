using System.Security.Claims;
using System.Text;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// The session store's pure half (GH #6): the row key is a hash a cookie cannot be rebuilt from, the stored ticket is ciphertext, and
/// a ticket that does not open is no session rather than an exception.
/// </summary>
public sealed class HostSessionCodecTests
{
    private const string RefreshToken = "refresh-token-that-must-never-be-readable";

    private static readonly IDataProtector Protector = new EphemeralDataProtectionProvider().CreateProtector(HostSessionCodec.Purpose);

    [Fact]
    public void A_session_id_is_256_random_bits_and_its_row_key_is_its_sha256()
    {
        var id = HostSessionCodec.NewId();

        Assert.Equal(43, id.Length);
        Assert.NotEqual(id, HostSessionCodec.NewId());
        Assert.Equal(
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(id))),
            HostSessionCodec.Hash(id));
        Assert.NotEqual(id, HostSessionCodec.Hash(id));
    }

    [Fact]
    public void A_thousand_session_ids_are_distinct_and_each_decodes_to_32_bytes()
    {
        var ids = Enumerable.Range(0, 1000).Select(_ => HostSessionCodec.NewId()).ToList();

        Assert.Equal(1000, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ids, id => Assert.Equal(32, Convert.FromBase64String(id.Replace('-', '+').Replace('_', '/') + "=").Length));
    }

    [Fact]
    public void A_protected_ticket_over_the_limit_is_measurable_before_it_is_stored()
    {
        var identity = new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString()), new Claim("bomb", new string('x', 20_000))], "test");
        var bytes = HostSessionCodec.Protect(Protector, new AuthenticationTicket(new ClaimsPrincipal(identity), "test"));

        Assert.True(bytes.Length > HostSessionCodec.MaxTicketBytes, $"{bytes.Length} bytes");
        Assert.Equal(16 * 1024, HostSessionCodec.MaxTicketBytes);
    }

    [Fact]
    public void A_protected_ticket_opens_again_and_does_not_hold_the_refresh_token_in_clear()
    {
        var bytes = HostSessionCodec.Protect(Protector, Ticket());

        Assert.False(Contains(bytes, Encoding.UTF8.GetBytes(RefreshToken)), "the stored ticket carries the refresh token in clear");
        var opened = HostSessionCodec.TryUnprotect(Protector, bytes);
        Assert.NotNull(opened);
        Assert.Equal(RefreshToken, opened.Properties.GetTokenValue("refresh_token"));
        Assert.Equal("user-1", opened.Principal.FindFirst("sub")?.Value);
    }

    [Fact]
    public void A_ticket_opens_only_with_the_protector_of_its_own_session_id()
    {
        var provider = new EphemeralDataProtectionProvider();
        var id = HostSessionCodec.NewId();
        var bytes = HostSessionCodec.Protect(HostSessionCodec.ProtectorFor(provider, id), Ticket());

        Assert.NotNull(HostSessionCodec.TryUnprotect(HostSessionCodec.ProtectorFor(provider, id), bytes));
        Assert.Null(HostSessionCodec.TryUnprotect(provider.CreateProtector(HostSessionCodec.Purpose), bytes));
        Assert.Null(HostSessionCodec.TryUnprotect(HostSessionCodec.ProtectorFor(provider, HostSessionCodec.NewId()), bytes));
    }

    [Fact]
    public void Damaged_bytes_are_no_ticket_and_no_exception()
    {
        Assert.Null(HostSessionCodec.TryUnprotect(Protector, [1, 2, 3, 4]));
        Assert.Null(HostSessionCodec.TryUnprotect(Protector, []));
    }

    [Fact]
    public void A_ticket_protected_by_another_key_ring_is_no_ticket()
    {
        var foreign = new EphemeralDataProtectionProvider().CreateProtector(HostSessionCodec.Purpose);

        Assert.Null(HostSessionCodec.TryUnprotect(Protector, HostSessionCodec.Protect(foreign, Ticket())));
    }

    [Fact]
    public void Bytes_that_open_but_are_not_a_ticket_are_no_ticket()
    {
        Assert.Null(HostSessionCodec.TryUnprotect(Protector, Protector.Protect(Encoding.UTF8.GetBytes("not a ticket"))));
    }

    private static AuthenticationTicket Ticket()
    {
        var properties = new AuthenticationProperties();
        properties.StoreTokens([new AuthenticationToken { Name = "refresh_token", Value = RefreshToken }]);
        return new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "user-1")], "test")), properties, "Bff");
    }

    private static bool Contains(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;
}
