namespace ErpCore.Api.Pages;

/// <summary>
/// The two cookies of signing in with a user name (ERPCO-782). The company code is no secret: it only saves typing it again at
/// the same computer. The ticket carries the step from the first password to the worker's own, for ten minutes, and the browser
/// sends it with this site's own requests only. Both follow the login cookie: <c>__Host-</c> and Secure outside Development.
/// </summary>
internal static class SignInCookies
{
    private const string Company = "erpcore-company";

    private const string Ticket = "erpcore-first";

    public static string? RememberedCompanyCode(this HttpContext context) => context.Request.Cookies[Name(context, Company)];

    public static void RememberCompanyCode(this HttpContext context, string code) =>
        context.Response.Cookies.Append(Name(context, Company), code, Options(context, SameSiteMode.Lax, TimeSpan.FromDays(365)));

    public static void ForgetCompanyCode(this HttpContext context) =>
        context.Response.Cookies.Delete(Name(context, Company), Options(context, SameSiteMode.Lax, maxAge: null));

    public static string? OwnPasswordTicket(this HttpContext context) => context.Request.Cookies[Name(context, Ticket)];

    public static void KeepOwnPasswordTicket(this HttpContext context, string ticket) =>
        context.Response.Cookies.Append(Name(context, Ticket), ticket, Options(context, SameSiteMode.Strict, TimeSpan.FromMinutes(10)));

    public static void DropOwnPasswordTicket(this HttpContext context) =>
        context.Response.Cookies.Delete(Name(context, Ticket), Options(context, SameSiteMode.Strict, maxAge: null));

    private static bool Secure(HttpContext context) =>
        !context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment();

    private static string Name(HttpContext context, string name) => Secure(context) ? $"__Host-{name}" : name;

    private static CookieOptions Options(HttpContext context, SameSiteMode sameSite, TimeSpan? maxAge) => new()
    {
        HttpOnly = true,
        IsEssential = true,
        MaxAge = maxAge,
        Path = "/",
        SameSite = sameSite,
        Secure = Secure(context),
    };
}
