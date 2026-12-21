namespace ErpCore.IntegrationTests.Auth;

/// <summary>The T78-13 guard's address match and failure excerpt on their own, without a server (GH #718).</summary>
public sealed class LogLeakTests
{
    private const string Email = "trace.user@example.test";

    private const string Jws = "eyJhbGciOiJSUzI1NiIsInR5cCI6ImF0K2p3dCJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.c2lnbmF0dXJlLWJ5dGVz";

    public static TheoryData<string> EmailHits => new()
    {
        "user " + Email + " signed in",
        "normalized " + Email.ToUpperInvariant() + " found",
        "GET /connect/authorize?login_hint=" + Uri.EscapeDataString(Email) + "&x=1",
        "GET /connect/authorize?login_hint=" + Uri.EscapeDataString(Email).ToUpperInvariant() + "&x=1",
    };

    [Theory]
    [MemberData(nameof(EmailHits))]
    public void An_address_is_found_in_any_case_and_url_encoded(string line) =>
        Assert.Contains(LogLeak.EmailForms(Email), form => LogLeak.Find(line, form.Value, form.Comparison) is not null);

    [Fact]
    public void Another_address_is_not_an_address_hit() =>
        Assert.DoesNotContain(LogLeak.EmailForms(Email), form => LogLeak.Find("user other.user@example.test signed in", form.Value, form.Comparison) is not null);

    [Fact]
    public void The_excerpt_sits_on_the_match_also_when_its_case_differs()
    {
        var line = new string('x', 40) + " login " + Email.ToUpperInvariant() + " done";

        var excerpt = LogLeak.Find(line, Email, StringComparison.OrdinalIgnoreCase);

        Assert.Equal("…xxxxxxxxxxxxx login TRACE.US…(23 chars) done", excerpt);
    }

    [Fact]
    public void The_excerpt_shows_where_a_token_is_but_not_the_token()
    {
        var line = "Authorization: Bearer " + Jws + " sent to the api";

        var excerpt = LogLeak.FindJwt(line);

        Assert.NotNull(excerpt);
        Assert.DoesNotContain(Jws[8..], excerpt, StringComparison.Ordinal);
        Assert.Equal($"…thorization: Bearer eyJhbGci…({Jws.Length} chars) sent to the api", excerpt);
    }

    [Fact]
    public void A_line_without_the_value_has_no_excerpt()
    {
        Assert.Null(LogLeak.Find("nothing here", Email, StringComparison.OrdinalIgnoreCase));
        Assert.Null(LogLeak.FindJwt("state=AAAAeyJBBBB"));
    }
}
