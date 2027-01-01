using System.Net;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The account pages of the approved design: the language switch on each of them, and the states that answer a form without
/// showing it again.
/// </summary>
public sealed class AccountPageSwitchTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task The_chosen_language_beats_the_browser_and_the_switch_keeps_the_token_query()
    {
        Speak("az");

        var html = await TextAsync(await _harness.Client.GetAsync("/Account/ResetPassword?userId=42&code=a-b_c&lang=en", Ct));

        Assert.Contains("<html lang=\"en\">", html, StringComparison.Ordinal);
        Assert.Contains("Save the password", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Account/ResetPassword?userId=42&code=a-b_c&lang=az\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_choice_is_kept_for_the_next_page_and_for_the_answer_to_a_form()
    {
        Speak("en");
        await _harness.Client.GetAsync("/Account/Login?lang=az", Ct);

        var form = await (await _harness.Client.GetAsync("/Account/ForgotPassword", Ct)).Content.ReadAsStringAsync(Ct);
        Assert.Contains("<html lang=\"az\">", form, StringComparison.Ordinal);

        var answer = await TextAsync(await _harness.Client.PostAsync(
            "/Account/ForgotPassword",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = "nobody@example.com",
                ["__RequestVerificationToken"] = BffHarness.HiddenValue(form, "__RequestVerificationToken"),
            }),
            Ct));
        Assert.Contains("<html lang=\"az\">", answer, StringComparison.Ordinal);
        Assert.Contains("Keçid göndərildi", answer, StringComparison.Ordinal);
        Assert.Contains("Keçid 24 saat qüvvədədir.", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("<form", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pick_is_left_for_the_app_to_read_once()
    {
        var picked = await _harness.Client.GetAsync("/Account/Login?lang=az", Ct);
        var cookie = Assert.Single(
            picked.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("erpcore.lang.picked=", StringComparison.Ordinal));
        Assert.StartsWith("erpcore.lang.picked=az;", cookie, StringComparison.Ordinal);
        Assert.DoesNotContain("httponly", cookie, StringComparison.OrdinalIgnoreCase);

        // A page that only remembers the choice leaves nothing: the app must not take an old pick for a new one.
        var next = await _harness.Client.GetAsync("/Account/ForgotPassword", Ct);
        Assert.DoesNotContain(
            next.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
            value => value.StartsWith("erpcore.lang.picked=", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("none", false)] // a bookmark or a typed address
    [InlineData("cross-site", false)] // a link kept in another site or a mail
    [InlineData("same-origin", true)] // the switch on the page itself
    public async Task Only_a_click_on_the_switch_is_a_pick_for_the_app(string site, bool picked)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Account/Login?lang=az");
        request.Headers.Add("Sec-Fetch-Site", site);

        var response = await _harness.Client.SendAsync(request, Ct);

        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        // The pages speak the language of the address however it was opened (GH #865).
        Assert.Contains(cookies, value => value.StartsWith("erpcore.lang=az;", StringComparison.Ordinal));
        Assert.Equal(picked, cookies.Exists(value => value.StartsWith("erpcore.lang.picked=", StringComparison.Ordinal)));
    }

    /// <summary>The app starts in this language (ERPCO-999), so its script must read the cookie however the page was opened.</summary>
    [Fact]
    public async Task The_app_can_read_the_language_of_a_page_opened_by_its_address()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Account/SignUp?lang=az");
        request.Headers.Add("Sec-Fetch-Site", "none");

        var response = await _harness.Client.SendAsync(request, Ct);

        var cookie = Assert.Single(
            response.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("erpcore.lang=", StringComparison.Ordinal));
        Assert.StartsWith("erpcore.lang=az;", cookie, StringComparison.Ordinal);
        Assert.DoesNotContain("httponly", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_answer_to_a_form_is_not_a_pick()
    {
        var form = await (await _harness.Client.GetAsync("/Account/ForgotPassword", Ct)).Content.ReadAsStringAsync(Ct);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/Account/ForgotPassword?lang=az")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["Email"] = "nobody@example.com",
                ["__RequestVerificationToken"] = BffHarness.HiddenValue(form, "__RequestVerificationToken"),
            }),
        };
        request.Headers.Add("Sec-Fetch-Site", "same-origin");

        var response = await _harness.Client.SendAsync(request, Ct);

        Assert.Contains("Keçid göndərildi", await TextAsync(response), StringComparison.Ordinal);
        Assert.DoesNotContain(
            response.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
            value => value.StartsWith("erpcore.lang.picked=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_language_the_pages_do_not_speak_is_ignored()
    {
        Speak("az");

        var response = await _harness.Client.GetAsync("/Account/Login?lang=ru", Ct);

        Assert.Contains("<html lang=\"az\">", await TextAsync(response), StringComparison.Ordinal);
        Assert.DoesNotContain(
            response.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
            cookie => cookie.StartsWith("erpcore.lang", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_switch_does_not_repeat_a_foreign_return_url()
    {
        var html = await TextAsync(await _harness.Client.GetAsync("/Account/Login?returnUrl=https%3A%2F%2Fevil.example%2F", Ct));

        Assert.Contains("href=\"/Account/Login?returnUrl=%2F&lang=az\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("evil.example", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_finished_sign_up_says_to_check_the_mailbox_and_shows_no_form()
    {
        var page = await (await _harness.Client.GetAsync("/Account/SignUp", Ct)).Content.ReadAsStringAsync(Ct);

        var answer = await TextAsync(await _harness.Client.PostAsync(
            "/Account/SignUp",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["CompanyName"] = "Acme",
                ["CountryCode"] = "AZ",
                ["BaseCurrency"] = "AZN",
                ["VatPayer"] = "no",
                ["Email"] = $"user-{Guid.NewGuid():N}@example.com",
                ["Password"] = BffHarness.Password,
                ["__RequestVerificationToken"] = BffHarness.HiddenValue(page, "__RequestVerificationToken"),
            }),
            Ct));

        Assert.Contains("The link is valid for 24 hours.", answer, StringComparison.Ordinal);
        Assert.Contains("href=\"/Account/ResendConfirmation\"", answer, StringComparison.Ordinal);
        Assert.DoesNotContain("<form", answer, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_closed_sign_up_shows_no_form_in_the_chosen_language()
    {
        await using var closed = new BffHarness(postgres, new Dictionary<string, string?> { ["Identity__SignUp__Enabled"] = "false" });
        await closed.InitializeAsync();

        var html = await TextAsync(await closed.NewBrowser().GetAsync("/Account/SignUp?lang=az", Ct));

        Assert.Contains("Qeydiyyat bağlıdır", html, StringComparison.Ordinal);
        Assert.Contains("Bu serverdə yeni şirkət yaradılmır.", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/Account/Invitations\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<form", html, StringComparison.Ordinal);
    }

    private void Speak(string language) => _harness.Client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);

    private static async Task<string> TextAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));
    }
}
