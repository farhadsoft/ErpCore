using ErpCore.Api.Hosting;
using ErpCore.SharedKernel;

namespace ErpCore.Api.Pages;

/// <summary>
/// The language of the account pages: the one the reader chose with the page's switch, otherwise Azerbaijani when the browser
/// prefers it over English, and English in every other case. A fixed text is
/// looked up by its English sentence and a refusal by its error code; what has no translation stays in English.
/// </summary>
internal static class PageText
{
    private const string AzerbaijaniCode = "az";
    private const string EnglishCode = "en";

    /// <summary>The query parameter of the switch's links.</summary>
    private const string ChoiceQuery = "lang";

    /// <summary>
    /// The cookie that keeps the choice on the pages reached afterwards. The app reads it too, to start in that language until one is
    /// chosen there (ERPCO-999), so it is not HttpOnly; it holds only a language code.
    /// </summary>
    private const string ChoiceCookie = "erpcore.lang";

    /// <summary>
    /// Tells the app which language was just picked here (GH #815). A script reads it once and removes it, so it is not HttpOnly;
    /// it holds only a language code, and the app takes no other value.
    /// </summary>
    private const string PickedCookie = "erpcore.lang.picked";

    public static IReadOnlyDictionary<string, string> Azerbaijani { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Join your company on ErpCore"] = "ErpCore-da şirkətinizə qoşulun",
        ["Confirm your email address"] = "E-poçt ünvanınızı təsdiqləyin",
        ["Forgot your password?"] = "Şifrəni unutmusunuz?",
        ["Your invitations"] = "Dəvətləriniz",
        ["Sign in"] = "Daxil ol",
        ["Resend the confirmation email"] = "Təsdiq məktubunu yenidən göndər",
        ["Choose a new password"] = "Yeni şifrə seçin",
        ["Create a company account"] = "Şirkət hesabı yaradın",

        ["Choose a password (at least 12 characters)"] = "Şifrə seçin (ən azı 12 simvol)",
        ["Email"] = "E-poçt",
        ["Password"] = "Şifrə",
        ["New password (at least 12 characters)"] = "Yeni şifrə (ən azı 12 simvol)",
        ["Company name"] = "Şirkətin adı",
        ["Country"] = "Ölkə",
        ["VAT rates are ready for Azerbaijan, Poland, Ukraine and Germany. In other countries products cannot be added yet."] =
            "ƏDV dərəcələri Azərbaycan, Polşa, Ukrayna və Almaniya üçün hazırdır. Başqa ölkələrdə hələ məhsul əlavə etmək olmur.",
        ["Base currency"] = "Əsas valyuta",
        ["Does the company pay VAT?"] = "Şirkət ƏDV ödəyicisidir?",
        ["Yes"] = "Bəli",
        ["No"] = "Xeyr",
        ["If not, VAT is added to no document."] = "Deyilsə, heç bir sənədə ƏDV əlavə olunmur.",
        ["Tax ID"] = "VÖEN",
        ["Required if the company pays VAT."] = "Şirkət ƏDV ödəyicisidirsə, məcburidir.",
        ["At least 12 characters, with an upper-case letter, a lower-case letter, a digit and a symbol."] =
            "Ən azı 12 simvol: böyük hərf, kiçik hərf, rəqəm və işarə olmalıdır.",
        ["Answer whether the company pays VAT."] = "Şirkətin ƏDV ödəyicisi olub-olmadığını seçin.",
        ["Your email"] = "E-poçt ünvanınız",
        ["Your first and last name"] = "Adınız və soyadınız",
        ["It is written on your documents."] = "Sənədlərinizə bu ad yazılır.",

        ["Save the password and accept"] = "Şifrəni yadda saxla və qəbul et",
        ["Send a reset link"] = "Bərpa keçidi göndər",
        ["Accept"] = "Qəbul et",
        ["Send the link again"] = "Keçidi yenidən göndər",
        ["Save the password"] = "Şifrəni yadda saxla",
        ["Create account"] = "Hesab yarat",

        ["Go to sign in"] = "Daxil olma səhifəsinə keç",
        ["Back to sign in"] = "Daxil olma səhifəsinə qayıt",
        ["Open ErpCore"] = "ErpCore-u aç",
        ["Create an account"] = "Hesab yaradın",
        ["I already have an account"] = "Artıq hesabım var",
        ["This server does not take new company accounts. Ask an administrator of your company for an invitation."] =
            "Bu serverdə yeni şirkət yaradılmır. Qoşulmaq üçün şirkət administratorundan dəvət istəyin.",

        ["No invitation is waiting for you."] = "Sizi gözləyən dəvət yoxdur.",
        ["invited by {0}"] = "{0} tərəfindən dəvət olunub",
        ["valid until {0}"] = "{0} tarixinə qədər etibarlıdır",
        ["This invitation has expired. Ask the company to send it again."] =
            "Bu dəvətin vaxtı bitib. Şirkətdən onu yenidən göndərməsini xahiş edin.",

        ["This link is no longer valid. Ask for a new invitation."] = "Bu keçid artıq etibarlı deyil. Yeni dəvət istəyin.",
        ["Your password is saved and you have joined the company."] = "Şifrəniz saxlanıldı və şirkətə qoşuldunuz.",
        ["The link is incomplete."] = "Keçid natamamdır.",
        ["Your email address is confirmed. You can sign in now."] = "E-poçt ünvanınız təsdiqləndi. İndi daxil ola bilərsiniz.",
        ["Enter your email address."] = "E-poçt ünvanınızı yazın.",
        ["If that address belongs to an account, a reset link is on its way."] =
            "Bu ünvana aid hesab varsa, bərpa keçidi göndərilir.",
        ["The invitation is accepted. The company is available at your next sign-in."] =
            "Dəvət qəbul edildi. Şirkət növbəti girişinizdə əlçatan olacaq.",
        ["Enter your email or user name and your password."] = "E-poçt və ya istifadəçi adınızı və şifrənizi yazın.",
        ["You can ask for a new link below."] = "Aşağıdan yeni keçid istəyə bilərsiniz.",
        ["If that address belongs to an account that still needs confirming, a new link is on its way."] =
            "Bu ünvan hələ təsdiqlənməmiş hesaba aiddirsə, yeni keçid göndərilir.",
        ["The password is saved. You can sign in now."] = "Şifrə saxlanıldı. İndi daxil ola bilərsiniz.",
        ["Fill in the company and your account."] = "Şirkət və hesab məlumatlarını doldurun.",
        ["Check your email: the message holds the link that activates the account."] =
            "E-poçtunuzu yoxlayın: məktubda hesabı aktivləşdirən keçid var.",
        ["Create company and account"] = "Şirkət və hesab yarat",
        ["Reset your password"] = "Şifrəni bərpa et",
        ["New password"] = "Yeni şifrə",
        ["Accept the invitation"] = "Dəvəti qəbul et",
        ["Invitations"] = "Dəvətlər",
        ["Sign-up is closed"] = "Qeydiyyat bağlıdır",
        ["My invitations"] = "Dəvətlərim",
        ["Check your email"] = "E-poçtunuzu yoxlayın",
        ["The link is valid for 24 hours."] = "Keçid 24 saat qüvvədədir.",
        ["This test copy sends no e-mail. Your link is in the log:"] = "Bu sınaq nüsxəsi e-poçt göndərmir. Keçidiniz jurnaldadır:",
        ["No email? Send it again"] = "Məktub gəlmədi? Yenidən göndər",
        ["Email confirmed"] = "E-poçt təsdiqləndi",
        ["The password you chose at sign-up"] = "Qeydiyyat zamanı seçdiyiniz şifrə",
        ["Confirm the address"] = "Ünvanı təsdiqlə",
        ["I do not know that password"] = "Həmin şifrəni bilmirəm",
        ["Confirmation failed"] = "Təsdiq alınmadı",
        ["Send a new link"] = "Yeni keçid göndər",
        ["Message sent"] = "Məktub göndərildi",
        ["Link sent"] = "Keçid göndərildi",
        ["Password changed"] = "Şifrə dəyişdirildi",
        ["You have joined the company"] = "Şirkətə qoşuldunuz",
        ["Invitation not accepted"] = "Dəvət qəbul olunmadı",
        ["Invitations sent to {0}"] = "{0} ünvanına gələn dəvətlər",
        ["Company: {0}"] = "Şirkət: {0}",
        ["Email: {0}"] = "E-poçt: {0}",
        ["Roles: {0}"] = "Rollar: {0}",
        ["You will get an email when a new invitation arrives."] = "Yeni dəvət gələndə e-poçtla xəbər veriləcək.",
        ["Back to ErpCore"] = "ErpCore-a qayıt",
        ["Language"] = "Dil",
        ["open-source ERP"] = "açıq mənbəli ERP",
        ["Email or user name"] = "E-poçt və ya istifadəçi adı",
        ["This computer remembers the company code ({0}): the name is enough."] =
            "Bu kompüter şirkət kodunu ({0}) xatırlayır: ad kifayətdir.",
        ["Forget the code"] = "Kodu unut",
        ["Workers who sign in with a user name: ask your administrator for a new first password."] =
            "İstifadəçi adı ilə daxil olan işçilər: yeni ilk şifrəni administratordan istəyin.",
        ["Choose your own password"] = "Öz şifrənizi seçin",
        ["The first password works once. Now choose your own."] = "İlk şifrə bir dəfəlikdir. İndi öz şifrənizi seçin.",
        ["Your new password"] = "Yeni şifrəniz",
        ["At least 10 characters. Not containing your name, and not a common password."] =
            "Ən azı 10 simvol. İçində adınız olmasın, hamının bildiyi sadə şifrə olmasın.",
        ["Show the password"] = "Şifrəni göstər",
        ["Save and sign in"] = "Yadda saxla və daxil ol",
        ["New password: it has {0} characters, at least 10 are needed. Type a longer one."] =
            "Yeni şifrə: {0} simvoldur, ən azı 10 lazımdır. Daha uzun yazın.",
        ["New password: it has more than 128 characters. Type a shorter one."] =
            "Yeni şifrə: 128 simvoldan uzundur. Daha qısa yazın.",
        ["New password: it contains your name ({0}). Leave the name out."] = "Yeni şifrə: içində adınız ({0}) var. Adı çıxarın.",
        ["New password: it is too common. Type another."] = "Yeni şifrə: çox sadədir, hamı bilir. Başqasını yazın.",
        ["New password: same as the first one. Type another."] = "Yeni şifrə: ilk şifrə ilə eynidir. Başqasını yazın.",
        ["This step is not valid any more. Sign in again with the first password."] =
            "Bu addım artıq etibarlı deyil. İlk şifrə ilə yenidən daxil olun.",
        ["Too many attempts"] = "Həddən artıq cəhd",
        [AuthRateLimitChecks.TooMany] = "Həddən artıq cəhd edildi. Sonra yenidən yoxlayın.",
    };

    /// <summary>The roles every company starts with, by stored name, in the words of the app's member list.</summary>
    private static readonly Dictionary<string, string> AzerbaijaniRoles = new(StringComparer.Ordinal)
    {
        ["Admin"] = "Administrator",
        ["Accountant"] = "Mühasib",
        ["Cashier"] = "Kassir",
        ["Shop expenses"] = "Mağaza xərci",
        ["Sales"] = "Satış",
        ["Shop manager"] = "Satıcı-menecer",
        ["Warehouse"] = "Anbar",
        ["Price editor"] = "Qiymət redaktoru",
    };

    /// <summary>The refusals a page can show, by error code: their English text comes from the module that refused.</summary>
    public static IReadOnlyDictionary<string, string> AzerbaijaniErrors { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["identity.invalid_company_name"] = "Şirkətin adı 1–200 simvoldan ibarət olmalı və idarəedici simvol ehtiva etməməlidir.",
        ["identity.invalid_country"] = "Ölkə iki hərfli ISO 3166 kodu olmalıdır, məsələn AZ.",
        ["identity.invalid_currency"] = "Valyuta üç hərfli ISO 4217 kodu olmalıdır, məsələn AZN.",
        ["identity.invalid_tax_id"] = "VÖEN ən çox 20 simvol ola bilər.",
        ["identity.tax_id_required"] = "ƏDV ödəyicisi olan şirkətin VÖEN-i yazılmalıdır: VÖEN-i yazın və ya ƏDV ödəyicisi olmadığınızı seçin.",
        ["identity.invalid_email"] = "Düzgün e-poçt ünvanı yazın.",
        ["identity.employee_name_invalid"] = "Adınızı yazın: ən çox 100 simvol, gizli və ya idarəedici simvol olmadan.",
        ["identity.invalid_password"] =
            "Şifrə 12–128 simvoldan ibarət olmalı, içində latın əlifbasının böyük və kiçik hərfi, rəqəm və xüsusi simvol olmalıdır.",
        ["identity.email_not_confirmed"] = "Əvvəlcə e-poçt ünvanınızı təsdiqləyin: keçid aldığınız məktubdadır.",
        ["identity.invalid_credentials"] =
            "E-poçt, istifadəçi adı və ya şifrə yanlışdır, ya da həddən artıq cəhd edilib. Bir az sonra yenidən yoxlayın. "
            + "İşçi yeni ilk şifrəni administratordan istəyir; e-poçtla daxil olan isə şifrəsini özü sıfırlaya bilər.",
        ["identity.first_password_expired"] = "İlk şifrənin vaxtı bitib. Administratordan yeni ilk şifrə istəyin.",
        ["identity.first_password_step_expired"] = "Bu addım artıq etibarlı deyil. İlk şifrə ilə yenidən daxil olun.",
        ["identity.worker_disabled"] = "Şifrəniz yadda saxlanmadı: hesabınız deaktiv edilib. Administratora müraciət edin.",
        ["identity.invalid_token"] = "Keçid artıq etibarlı deyil. Yenisini istəyin.",
        ["identity.not_the_sign_up_password"] = "Bu, qeydiyyat zamanı seçilən şifrə deyil. Onu bilmirsinizsə, şifrəni bərpa edin.",
        ["identity.invitation_not_found"] = "Bu dəvət artıq etibarlı deyil.",
        ["identity.invitation_expired"] = "Bu dəvətin vaxtı bitib. Şirkətdən onu yenidən göndərməsini xahiş edin.",
        ["identity.invitation_revoked"] = "Şirkət bu dəvəti geri götürüb.",
        ["identity.invitation_not_pending"] = "Bu dəvət artıq cavab gözləmir.",
        ["identity.invitation_link_invalid"] = "Bu keçid artıq etibarlı deyil. Yeni dəvət istəyin.",
    };

    /// <summary>
    /// The code for the page's <c>lang</c>: the reader's choice (the address first, then the cookie), otherwise the first of
    /// Azerbaijani and English in the browser's order of preference.
    /// </summary>
    public static string Language(this HttpContext context) =>
        Supported(context.Request.Query[ChoiceQuery])
        ?? Supported(context.Request.Cookies[ChoiceCookie])
        ?? context.Request.GetTypedHeaders().AcceptLanguage
            .Where(entry => entry.Quality is null or > 0)
            .OrderByDescending(entry => entry.Quality ?? 1)
            .Select(entry => Supported(entry.Value.Value?.Split('-')[0]))
            .FirstOrDefault(language => language is not null)
        ?? EnglishCode;

    /// <summary>Keeps a choice made in this request's address, so the next page and the answer to a form speak it too.</summary>
    public static void RememberLanguage(this HttpContext context)
    {
        if (Supported(context.Request.Query[ChoiceQuery]) is { } chosen)
        {
            context.Response.Cookies.Append(ChoiceCookie, chosen, new CookieOptions
            {
                HttpOnly = false,
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(365),
                SameSite = SameSiteMode.Lax,
                Secure = context.Request.IsHttps,
            });

            if (context.IsSwitchClick())
            {
                context.Response.Cookies.Append(PickedCookie, chosen, new CookieOptions
                {
                    HttpOnly = false,
                    IsEssential = true,
                    MaxAge = TimeSpan.FromDays(1),
                    SameSite = SameSiteMode.Lax,
                    Secure = context.Request.IsHttps,
                });
            }
        }
    }

    /// <summary>
    /// Whether this page was reached from the switch itself (GH #865). A bookmarked or typed <c>?lang=</c> address is not a new
    /// pick and must not override a later choice made in the app, and neither is the answer to a form. A browser says where a
    /// navigation came from in <c>Sec-Fetch-Site</c> (<c>Referer</c> is switched off); it sends none over plain HTTP, and there
    /// the address is still taken for a pick.
    /// </summary>
    private static bool IsSwitchClick(this HttpContext context) =>
        HttpMethods.IsGet(context.Request.Method)
        && context.Request.Headers["Sec-Fetch-Site"].ToString() is "" or "same-origin";

    /// <summary>
    /// This page in another language. The rest of the query stays, so a link with a token keeps working; a return URL is carried
    /// only as <see cref="PageUrls.Local"/> accepts it, so the page still never echoes a foreign one.
    /// </summary>
    public static string LanguageLink(this HttpContext context, string language)
    {
        var query = context.Request.Query
            .Where(parameter => !parameter.Key.Equals(ChoiceQuery, StringComparison.OrdinalIgnoreCase))
            .SelectMany(parameter => parameter.Value.Select(value => KeyValuePair.Create(
                parameter.Key,
                parameter.Key.Equals("returnUrl", StringComparison.OrdinalIgnoreCase) ? PageUrls.Local(value) : value)))
            .Append(KeyValuePair.Create(ChoiceQuery, (string?)language));

        return context.Request.PathBase.Add(context.Request.Path).ToUriComponent() + QueryString.Create(query).ToUriComponent();
    }

    private static string? Supported(string? code) => code?.ToLowerInvariant() switch
    {
        AzerbaijaniCode => AzerbaijaniCode,
        EnglishCode => EnglishCode,
        _ => null,
    };

    public static string T(this HttpContext context, string english) =>
        context.Language() == AzerbaijaniCode && Azerbaijani.TryGetValue(english, out var text) ? text : english;

    /// <summary>Role names as one line; a role that is not a starter one keeps its stored name.</summary>
    public static string RoleNames(this HttpContext context, IEnumerable<string> roles) =>
        string.Join(", ", roles.Select(name =>
            context.Language() == AzerbaijaniCode && AzerbaijaniRoles.TryGetValue(name, out var text) ? text : name));

    public static string T(this HttpContext context, Error error) =>
        context.Language() == AzerbaijaniCode && AzerbaijaniErrors.TryGetValue(error.Code, out var text) ? text : error.Message;
}
