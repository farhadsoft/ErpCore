using System.Net;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The person's name is asked where the account starts, at sign-up and where an invitation is accepted, so the app does not stop
/// the first document to ask it (ERPCO-762, point 14). It becomes the user's employee record in that company.
/// </summary>
public sealed class AccountNameTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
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
    public async Task The_name_typed_at_sign_up_is_the_first_employee()
    {
        var email = NewEmail("owner");

        await SignUpOnPageAsync(email, "  Leyla Aliyeva  ");

        Assert.Equal(["Acme:Leyla Aliyeva"], await EmployeesOfAsync(email));
    }

    [Fact]
    public async Task A_name_that_shows_nothing_refuses_the_sign_up()
    {
        var email = NewEmail("owner");

        var answer = await SignUpOnPageAsync(email, "\u200B");

        Assert.Contains("Enter a visible name of at most 100 characters", answer, StringComparison.Ordinal);
        Assert.Empty(await RowsAsync($"SELECT id::text FROM identity.\"AspNetUsers\" WHERE email = '{email}'"));
    }

    [Fact]
    public async Task A_new_user_who_accepts_through_the_link_is_named_in_the_inviting_company()
    {
        await AdminAsync();
        var invited = NewEmail("invited");
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);

        var answer = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), _harness.InvitationLinkFor(invited), yourName: "Rashad");

        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(["Acme:Rashad"], await EmployeesOfAsync(invited));
    }

    [Fact]
    public async Task A_signed_in_user_who_accepts_on_the_invitations_page_is_named_there_only()
    {
        var invited = NewEmail("invited");
        await _harness.SignUpAsync(invited, company: "Globex");
        await _harness.ConfirmAsync(invited);
        await AdminAsync();
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);

        await AcceptOnPageAsync(invited, "Nigar");

        Assert.Equal(["Acme:Nigar"], await EmployeesOfAsync(invited));
    }

    [Fact]
    public async Task A_bad_name_leaves_the_invitation_waiting()
    {
        var invited = NewEmail("invited");
        await AdminAsync();
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);

        var answer = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), _harness.InvitationLinkFor(invited), yourName: "\u200B");

        Assert.Contains(
            "Enter a visible name of at most 100 characters in \"Your first and last name\"",
            WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync(Ct)),
            StringComparison.Ordinal);
        Assert.Equal(["Invited:false"], await RowsAsync(
            "SELECT m.status || ':' || (u.password_hash IS NOT NULL)::text FROM identity.tenant_memberships m "
            + $"JOIN identity.\"AspNetUsers\" u ON u.id = m.user_id WHERE u.email = '{invited}'"));
        Assert.Empty(await EmployeesOfAsync(invited));
    }

    [Fact]
    public async Task A_name_the_company_already_gave_stays()
    {
        var invited = NewEmail("invited");
        await AdminAsync();
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
        var userId = Assert.Single(await RowsAsync($"SELECT id::text FROM identity.\"AspNetUsers\" WHERE email = '{invited}'"));
        var made = await _harness.PostJsonAsync("/api/identity/employees", new { name = "Anar (till 2)", userId });
        Assert.True(made.IsSuccessStatusCode, await made.Content.ReadAsStringAsync(Ct));

        var answer = await BffHarness.PostInvitationLinkAsync(_harness.NewBrowser(), _harness.InvitationLinkFor(invited), yourName: "Anar");

        Assert.Contains("you have joined the company", await answer.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(["Acme:Anar (till 2)"], await EmployeesOfAsync(invited));
    }

    private static string NewEmail(string who) => $"name-{who}-{Guid.NewGuid():N}@example.com";

    private async Task AdminAsync()
    {
        var admin = NewEmail("admin");
        await _harness.SignUpAsync(admin);
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
    }

    private async Task<string> SignUpOnPageAsync(string email, string name)
    {
        var page = await (await _harness.Client.GetAsync("/Account/SignUp", Ct)).Content.ReadAsStringAsync(Ct);
        var answer = await _harness.Client.PostAsync(
            "/Account/SignUp",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["CompanyName"] = "Acme",
                ["CountryCode"] = "PL",
                ["BaseCurrency"] = "PLN",
                ["VatPayer"] = "no",
                ["YourName"] = name,
                ["Email"] = email,
                ["Password"] = BffHarness.Password,
                ["__RequestVerificationToken"] = BffHarness.HiddenValue(page, "__RequestVerificationToken"),
            }),
            Ct);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        return WebUtility.HtmlDecode(await answer.Content.ReadAsStringAsync(Ct));
    }

    private async Task AcceptOnPageAsync(string email, string name)
    {
        using var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, email);
        var page = await (await browser.GetAsync("/Account/Invitations", Ct)).Content.ReadAsStringAsync(Ct);
        var accepted = await browser.PostAsync(
            "/Account/Invitations",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["invitationId"] = BffHarness.HiddenValue(page, "invitationId"),
                ["yourName"] = name,
                ["__RequestVerificationToken"] = BffHarness.HiddenValue(page, "__RequestVerificationToken"),
            }),
            Ct);
        Assert.Contains("The invitation is accepted.", await accepted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    /// <summary>The employee records of one login, each as its company and name, read as the owner of the database.</summary>
    private Task<List<string>> EmployeesOfAsync(string email) => RowsAsync(
        "SELECT t.name || ':' || e.name FROM identity.employees e JOIN identity.tenants t ON t.id = e.tenant_id "
        + $"JOIN identity.\"AspNetUsers\" u ON u.id = e.user_id WHERE u.email = '{email}' ORDER BY 1");

    private async Task<List<string>> RowsAsync(string sql)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.StringsAsync(owner, sql, Ct);
    }
}
