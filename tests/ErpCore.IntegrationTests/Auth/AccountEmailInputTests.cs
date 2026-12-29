using System.Net;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The account pages that take an email address refuse one that no account can have (too long, a control character, or not valid Unicode text) with
/// their own "enter your email address" answer (the sign-in page also asks for a user name, ERPCO-782), before any limit or lookup sees it.
/// </summary>
public sealed class AccountEmailInputTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    public static TheoryData<string, string> Inputs()
    {
        var data = new TheoryData<string, string>();
        foreach (var page in new[] { "Login", "ForgotPassword", "ResendConfirmation" })
        {
            data.Add(page, new string('a', 245) + "@example.com");
            data.Add(page, "a\uFFFEb@example.com");
            data.Add(page, "a\u0001b@example.com");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Inputs))]
    public async Task An_address_no_account_can_have_gets_the_pages_own_answer(string page, string email)
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = _harness.NewBrowser();
        var html = await (await browser.GetAsync("/Account/" + page, ct)).Content.ReadAsStringAsync(ct);

        var response = await browser.PostAsync("/Account/" + page, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = "Any-password-1A!",
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var answer = page == "Login" ? "Enter your email or user name and your password." : "Enter your email address";
        Assert.Contains(answer, await response.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
    }

    public static TheoryData<string> SignUpInputs() =>
        [new string('a', 245) + "@example.com", "a\uFFFEb@example.com", "a\u0001b@example.com"];

    [Theory]
    [MemberData(nameof(SignUpInputs))]
    public async Task The_sign_up_page_answers_an_address_no_account_can_have_with_its_own_message(string email)
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = _harness.NewBrowser();
        var html = await (await browser.GetAsync("/Account/SignUp", ct)).Content.ReadAsStringAsync(ct);

        var response = await browser.PostAsync("/Account/SignUp", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["CompanyName"] = "Another Co",
            ["CountryCode"] = "DE",
            ["BaseCurrency"] = "EUR",
            ["Email"] = email,
            ["Password"] = "Any-password-1A!",
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Fill in the company and your account.", await response.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
    }

    /// <summary>A form holding NUL is refused before any page reads it, so no account page sees such an address.</summary>
    [Theory]
    [InlineData("Login")]
    [InlineData("ForgotPassword")]
    [InlineData("ResendConfirmation")]
    [InlineData("SignUp")]
    public async Task An_address_with_nul_is_refused_before_the_page(string page)
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = _harness.NewBrowser();
        var html = await (await browser.GetAsync("/Account/" + page, ct)).Content.ReadAsStringAsync(ct);

        var response = await browser.PostAsync("/Account/" + page, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["CompanyName"] = "Another Co",
            ["CountryCode"] = "DE",
            ["BaseCurrency"] = "EUR",
            ["Email"] = "a\0b@example.com",
            ["Password"] = "Any-password-1A!",
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task An_address_of_the_longest_accepted_length_reaches_the_page()
    {
        var ct = TestContext.Current.CancellationToken;
        var browser = _harness.NewBrowser();
        var html = await (await browser.GetAsync("/Account/ForgotPassword", ct)).Content.ReadAsStringAsync(ct);

        var response = await browser.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = new string('a', 244) + "@example.com",
            ["__RequestVerificationToken"] = BffHarness.HiddenValue(html, "__RequestVerificationToken"),
        }), ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("a reset link is on its way", await response.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
    }
}
