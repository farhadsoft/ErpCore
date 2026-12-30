using System.Net;
using System.Text.RegularExpressions;
using ErpCore.Api.Pages;

namespace ErpCore.IntegrationTests.Auth;

/// <summary>
/// The account pages follow the browser's language: Azerbaijani when the browser prefers it over English, English otherwise,
/// for the fixed texts and for the reasons a request is refused.
/// </summary>
public sealed class AccountPageLanguageTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Theory]
    [InlineData(null, "en")]
    [InlineData("en-US,en;q=0.9", "en")]
    [InlineData("fr-FR,fr;q=0.9", "en")]
    [InlineData("en-US,az;q=0.5", "en")]
    [InlineData("az;q=0, en", "en")]
    [InlineData("az", "az")]
    [InlineData("az-Latn-AZ,az;q=0.9,en-US;q=0.8", "az")]
    [InlineData("ru-RU,az;q=0.8,en;q=0.5", "az")]
    [InlineData("en;q=0.5,az;q=0.9", "az")]
    public async Task The_page_language_is_the_one_the_browser_prefers(string? acceptLanguage, string language)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/Account/Login");
        if (acceptLanguage is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Language", acceptLanguage);
        }

        var html = await TextAsync(await _harness.Client.SendAsync(request, Ct));

        Assert.Contains($"<html lang=\"{language}\">", html, StringComparison.Ordinal);
        Assert.Contains(language == "az" ? "<title>Daxil ol · ErpCore</title>" : "<title>Sign in · ErpCore</title>", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/Account/Login", new[] { "E-poçt və ya istifadəçi adı", "Şifrə", ">Daxil ol</button>", "Hesab yaradın", "Şifrəni unutmusunuz?", "Təsdiq məktubunu yenidən göndər" })]
    [InlineData("/Account/OwnPassword", new[] { "Öz şifrənizi seçin", "Bu addım artıq etibarlı deyil. İlk şifrə ilə yenidən daxil olun.", "Daxil olma səhifəsinə qayıt" })]
    [InlineData("/Account/SignUp", new[] { "Şirkət hesabı yaradın", "Şirkətin adı", "Ölkə", "Azərbaycan", "Əsas valyuta", "Şirkət ƏDV ödəyicisidir?", "Bəli", "Xeyr", "VÖEN", "Adınız və soyadınız", "Sənədlərinizə bu ad yazılır.", "E-poçt ünvanınız", "Ən azı 12 simvol: böyük hərf, kiçik hərf, rəqəm və işarə olmalıdır.", "Hesab yarat", "Artıq hesabım var" })]
    [InlineData("/Account/ForgotPassword", new[] { "Şifrəni unutmusunuz?", "E-poçt", "Bərpa keçidi göndər", "Daxil olma səhifəsinə qayıt" })]
    [InlineData("/Account/ResendConfirmation", new[] { "Təsdiq məktubunu yenidən göndər", "Keçidi yenidən göndər", "Daxil olma səhifəsinə qayıt" })]
    [InlineData("/Account/ResetPassword", new[] { "Yeni şifrə seçin", "Yeni şifrə (ən azı 12 simvol)", "Şifrəni yadda saxla", "Daxil olma səhifəsinə keç" })]
    [InlineData("/Account/AcceptInvitation", new[] { "ErpCore-da şirkətinizə qoşulun", "Adınız və soyadınız", "Sənədlərinizə bu ad yazılır.", "Şifrə seçin (ən azı 12 simvol)", "Şifrəni yadda saxla və qəbul et" })]
    [InlineData("/Account/ConfirmEmail", new[] { "E-poçt ünvanınızı təsdiqləyin", "Keçid natamamdır.", "Daxil ol" })]
    [InlineData("/Account/ConfirmEmail?userId=00000000-0000-0000-0000-000000000001&code=abc", new[] { "Qeydiyyat zamanı seçdiyiniz şifrə", "Ünvanı təsdiqlə", "Həmin şifrəni bilmirəm" })]
    public async Task Every_account_page_is_in_Azerbaijani_for_an_Azerbaijani_browser(string path, string[] expected)
    {
        SpeakAzerbaijani();

        var html = await TextAsync(await _harness.Client.GetAsync(path, Ct));

        Assert.All(expected, text => Assert.Contains(text, html, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Answers_and_refusals_are_in_Azerbaijani()
    {
        SpeakAzerbaijani();
        var email = $"user-{Guid.NewGuid():N}@example.com";

        Assert.Contains(
            "Şifrə 12–128 simvoldan ibarət olmalı",
            await PostAsync("/Account/SignUp", SignUp(email, "short")),
            StringComparison.Ordinal);
        Assert.Contains(
            "Ölkə iki hərfli ISO 3166 kodu olmalıdır",
            await PostAsync("/Account/SignUp", SignUp(email, BffHarness.Password, country: "1")),
            StringComparison.Ordinal);
        Assert.Contains(
            "E-poçtunuzu yoxlayın",
            await PostAsync("/Account/SignUp", SignUp(email, BffHarness.Password)),
            StringComparison.Ordinal);
        Assert.Contains(
            "Əvvəlcə e-poçt ünvanınızı təsdiqləyin: keçid aldığınız məktubdadır. Aşağıdan yeni keçid istəyə bilərsiniz.",
            await PostAsync("/Account/Login", Credentials(email, BffHarness.Password)),
            StringComparison.Ordinal);
        Assert.Contains(
            "E-poçt, istifadəçi adı və ya şifrə yanlışdır, ya da həddən artıq cəhd edilib. Bir az sonra yenidən yoxlayın. İşçi yeni ilk şifrəni administratordan istəyir; e-poçtla daxil olan isə şifrəsini özü sıfırlaya bilər.",
            await PostAsync("/Account/Login", Credentials(email, "Wr0ng!Passw0rd#")),
            StringComparison.Ordinal);
        Assert.Contains(
            "E-poçt və ya istifadəçi adınızı və şifrənizi yazın.",
            await PostAsync("/Account/Login", Credentials(string.Empty, string.Empty)),
            StringComparison.Ordinal);
        Assert.Contains(
            "bərpa keçidi göndərilir",
            await PostAsync("/Account/ForgotPassword", new() { ["Email"] = email }),
            StringComparison.Ordinal);
        Assert.Contains(
            "yeni keçid göndərilir",
            await PostAsync("/Account/ResendConfirmation", new() { ["Email"] = email }),
            StringComparison.Ordinal);
        var unknown = Guid.NewGuid().ToString();
        Assert.Contains(
            "Keçid artıq etibarlı deyil. Yenisini istəyin.",
            await PostAsync($"/Account/ConfirmEmail?userId={unknown}&code=abc", new() { ["UserId"] = unknown, ["Code"] = "abc", ["Password"] = BffHarness.Password }),
            StringComparison.Ordinal);
        Assert.Contains(
            "Bu keçid artıq etibarlı deyil. Yeni dəvət istəyin.",
            await PostAsync("/Account/AcceptInvitation", new() { ["NewPassword"] = BffHarness.Password }),
            StringComparison.Ordinal);
    }

    /// <summary>GH #912: each message is written in the language of the page that asked for it.</summary>
    [Theory]
    [InlineData("az", "ErpCore hesabınızı təsdiqləyin", "E-poçt ünvanınızla ErpCore hesabı yaratmağa cəhd edilib", "ErpCore şifrənizi bərpa edin")]
    [InlineData("en", "Confirm your ErpCore account", "Someone tried to create an ErpCore account with your email", "Reset your ErpCore password")]
    public async Task The_account_emails_are_in_the_language_of_the_page(string language, string confirm, string exists, string reset)
    {
        _harness.Client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(language);
        var email = $"user-{Guid.NewGuid():N}@example.com";

        await PostAsync("/Account/SignUp", SignUp(email, BffHarness.Password));
        Assert.Equal(confirm, LastSubject(email));

        await PostAsync("/Account/SignUp", SignUp(email, BffHarness.Password));
        Assert.Equal(exists, LastSubject(email));

        await PostAsync("/Account/ResendConfirmation", new() { ["Email"] = email });
        Assert.Equal(confirm, LastSubject(email));

        var link = BffHarness.Link(_harness.Emails.Messages.Last(message => message.To == email).Text);
        await TextAsync(await _harness.Client.GetAsync(link.PathAndQuery, Ct));
        await PostAsync("/Account/ForgotPassword", new() { ["Email"] = email });
        Assert.Equal(reset, LastSubject(email));
    }

    private string LastSubject(string email) => _harness.Emails.Messages.Last(message => message.To == email).Subject;

    /// <summary>A server with sign-up switched off says so in the reader's language, on the page and to a posted form.</summary>
    [Fact]
    public async Task A_closed_sign_up_is_in_Azerbaijani()
    {
        await using var closed = new BffHarness(postgres, new Dictionary<string, string?> { ["Identity__SignUp__Enabled"] = "false" });
        await closed.InitializeAsync();
        closed.Client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("az");
        string[] expected =
        [
            "Qeydiyyat bağlıdır",
            "Bu serverdə yeni şirkət yaradılmır. Qoşulmaq üçün şirkət administratorundan dəvət istəyin.",
        ];

        var shown = await TextAsync(await closed.Client.GetAsync("/Account/SignUp", Ct));
        Assert.All(expected, text => Assert.Contains(text, shown, StringComparison.Ordinal));
        Assert.DoesNotContain("name=\"CompanyName\"", shown, StringComparison.Ordinal);

        var login = await (await closed.Client.GetAsync("/Account/Login", Ct)).Content.ReadAsStringAsync(Ct);
        var fields = SignUp($"user-{Guid.NewGuid():N}@example.com", BffHarness.Password);
        fields["__RequestVerificationToken"] = BffHarness.HiddenValue(login, "__RequestVerificationToken");
        var posted = await closed.Client.PostAsync("/Account/SignUp", new FormUrlEncodedContent(fields), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, posted.StatusCode);
        var refused = WebUtility.HtmlDecode(await posted.Content.ReadAsStringAsync(Ct));
        Assert.All(expected, text => Assert.Contains(text, refused, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_invitations_page_of_a_signed_in_user_is_in_Azerbaijani()
    {
        var email = $"user-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(email);
        await _harness.ConfirmAsync(email);
        await _harness.LoginAsync(email);
        SpeakAzerbaijani();

        var html = await TextAsync(await _harness.Client.GetAsync("/Account/Invitations", Ct));

        Assert.Contains("Dəvətləriniz", html, StringComparison.Ordinal);
        Assert.Contains("Sizi gözləyən dəvət yoxdur.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_invitation_is_shown_and_accepted_in_Azerbaijani()
    {
        var admin = $"admin-{Guid.NewGuid():N}@example.com";
        var invited = $"invited-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin);
        await _harness.ConfirmAsync(admin);
        await _harness.SignUpAsync(invited, company: "Globex");
        await _harness.ConfirmAsync(invited);
        await _harness.LoginAsync(admin);
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);

        using var browser = _harness.NewBrowser();
        await BffHarness.LoginAsync(browser, invited);
        browser.DefaultRequestHeaders.AcceptLanguage.ParseAdd("az");
        var page = await (await browser.GetAsync("/Account/Invitations", Ct)).Content.ReadAsStringAsync(Ct);
        var list = WebUtility.HtmlDecode(page);
        Assert.Contains($"{admin} tərəfindən dəvət olunub", list, StringComparison.Ordinal);
        Assert.Contains("Rollar: Satış", list, StringComparison.Ordinal);
        Assert.Contains(" tarixinə qədər etibarlıdır", list, StringComparison.Ordinal);
        Assert.Contains(">Qəbul et</button>", list, StringComparison.Ordinal);

        var accepted = await TextAsync(await browser.PostAsync(
            "/Account/Invitations",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["invitationId"] = BffHarness.HiddenValue(page, "invitationId"),
                ["__RequestVerificationToken"] = BffHarness.HiddenValue(page, "__RequestVerificationToken"),
            }),
            Ct));
        Assert.Contains("Dəvət qəbul edildi. Şirkət növbəti girişinizdə əlçatan olacaq.", accepted, StringComparison.Ordinal);
    }

    /// <summary>A sentence added to a page later must be given a translation, not be left to show in English.</summary>
    [Fact]
    public void Every_text_a_page_asks_for_has_an_Azerbaijani_translation()
    {
        var sources = Directory
            .EnumerateFiles(Path.Combine(RepositoryRoot(), "src", "Host", "ErpCore.Api", "Pages"), "*.cshtml*", SearchOption.AllDirectories)
            .Select(File.ReadAllText)
            .ToList();
        var asked = sources
            .SelectMany(source => Regex.Matches(source, "Context\\.T\\(\"([^\"]*)\"\\)"))
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.NotEmpty(asked);
        Assert.All(asked, text => Assert.Contains(text, PageText.Azerbaijani.Keys));
        Assert.DoesNotContain(sources, source => Regex.IsMatch(source, "Message = \\$?\""));

        // No sentence written straight into the markup of a page.
        var views = Directory.EnumerateFiles(Path.Combine(RepositoryRoot(), "src", "Host", "ErpCore.Api", "Pages", "Account"), "*.cshtml");
        Assert.DoesNotContain(views, view => Regex.IsMatch(File.ReadAllText(view), ">[^<>@{}]*[A-Za-z]{3,}[^<>@{}]*<"));
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "global.json")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException($"global.json not found above {AppContext.BaseDirectory}");
    }

    private void SpeakAzerbaijani() => _harness.Client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("az-AZ,az;q=0.9,en;q=0.8");

    private static Dictionary<string, string> SignUp(string email, string password, string country = "AZ") => new()
    {
        ["CompanyName"] = "Nümunə MMC",
        ["CountryCode"] = country,
        ["BaseCurrency"] = "AZN",
        ["VatPayer"] = "no",
        ["Email"] = email,
        ["Password"] = password,
    };

    private static Dictionary<string, string> Credentials(string email, string password) => new()
    {
        ["Email"] = email,
        ["Password"] = password,
    };

    /// <summary>Opens the form for its antiforgery token and posts it, like a browser.</summary>
    private async Task<string> PostAsync(string path, Dictionary<string, string> fields)
    {
        var form = await (await _harness.Client.GetAsync(path, Ct)).Content.ReadAsStringAsync(Ct);
        fields["__RequestVerificationToken"] = BffHarness.HiddenValue(form, "__RequestVerificationToken");
        return await TextAsync(await _harness.Client.PostAsync(path, new FormUrlEncodedContent(fields), Ct));
    }

    /// <summary>The page as the reader sees it: Razor writes letters outside Basic Latin as character references.</summary>
    private static async Task<string> TextAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync(Ct));
    }
}
