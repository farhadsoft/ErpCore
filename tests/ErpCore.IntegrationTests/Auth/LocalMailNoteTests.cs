using System.Net;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// A local test copy has no mail server, so the answers to sign-up, "resend" and "forgot password" say that the link is in the log
/// (ERPCO-784). An installation that sends mail never says it.
/// </summary>
public sealed class LocalMailNoteTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Note = "This test copy sends no e-mail. Your link is in the log:";

    private const string Command =
        @"docker compose -f deploy/docker-compose.local.yml logs erpcore-app | awk '/: http.*\/Account\//{link=$NF} END{print link}'";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("en", Note)]
    [InlineData("az", "Bu sınaq nüsxəsi e-poçt göndərmir. Keçidiniz jurnaldadır:")]
    public async Task Without_a_mail_server_the_answers_say_that_the_link_is_in_the_log(string language, string note)
    {
        await using var harness = new BffHarness(postgres);
        await harness.InitializeAsync();
        harness.Client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);

        var answers = await AnswersAsync(harness);

        Assert.All(answers, answer =>
        {
            Assert.Contains(note, answer, StringComparison.Ordinal);
            Assert.Contains(Command, answer, StringComparison.Ordinal);

            // The link is a secret of the mailbox: the page names the log, never the link.
            Assert.DoesNotContain("/Account/ConfirmEmail", answer, StringComparison.Ordinal);
            Assert.DoesNotContain("/Account/ResetPassword", answer, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task With_a_mail_server_the_answers_say_nothing_about_the_log(string environment)
    {
        var mailServer = new Dictionary<string, string?> { ["Email__Smtp__Host"] = "localhost", ["Email__From"] = "test@erpcore.local" };
        await using var harness = new BffHarness(postgres, mailServer, environment: environment);
        await harness.InitializeAsync();

        var answers = await AnswersAsync(harness);

        Assert.All(answers, answer =>
        {
            Assert.DoesNotContain(Note, answer, StringComparison.Ordinal);
            Assert.DoesNotContain("docker compose", answer, StringComparison.Ordinal);
        });
    }

    /// <summary>The pages after sign-up, "resend" and "forgot password", each one checked to be the answer of a sent message.</summary>
    private static async Task<string[]> AnswersAsync(BffHarness harness)
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        var signUp = await PostAsync(harness, "/Account/SignUp", new()
        {
            ["CompanyName"] = "Nümunə MMC",
            ["CountryCode"] = "AZ",
            ["BaseCurrency"] = "AZN",
            ["VatPayer"] = "no",
            ["Email"] = email,
            ["Password"] = BffHarness.Password,
        });
        var resend = await PostAsync(harness, "/Account/ResendConfirmation", new() { ["Email"] = email });
        var forgot = await PostAsync(harness, "/Account/ForgotPassword", new() { ["Email"] = email });

        // A refused form is shown again with its fields; an accepted one is not.
        Assert.All(new[] { signUp, resend, forgot }, answer => Assert.DoesNotContain("<form", answer, StringComparison.Ordinal));
        return [signUp, resend, forgot];
    }

    private static async Task<string> PostAsync(BffHarness harness, string path, Dictionary<string, string> fields)
    {
        var form = await (await harness.Client.GetAsync(path, Ct)).Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("docker compose", form, StringComparison.Ordinal);
        fields["__RequestVerificationToken"] = BffHarness.HiddenValue(form, "__RequestVerificationToken");
        var response = await harness.Client.PostAsync(path, new FormUrlEncodedContent(fields), Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Razor writes quotes and letters outside Basic Latin as character references.
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));
    }
}
