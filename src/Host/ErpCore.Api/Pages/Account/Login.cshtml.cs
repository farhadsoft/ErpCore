using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>
/// The token server's sign-in page. It is reached only through <c>/connect/authorize</c>, which sends the user here and back;
/// the SPA never posts to it. A person signs in with an email address, or, for a worker without one, a user name (ERPCO-782).
/// </summary>
[EnableRateLimiting(HostRateLimiting.SignInPolicy)]
internal sealed class LoginModel(IAccountService accounts, AuthRateLimitChecks limits) : PageModel
{
    /// <summary>The email address or the user name; the field keeps its first name, so nothing that posts this form changes.</summary>
    [BindProperty]
    public string Email { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    [BindProperty]
    public string? ReturnUrl { get; set; }

    public string? Message { get; private set; }

    public bool IsError { get; private set; }

    /// <summary>The company code this browser remembers, where the page should say so.</summary>
    public string? RememberedCode { get; private set; }

    public async Task OnGetAsync(string? returnUrl)
    {
        ReturnUrl = PageUrls.Local(returnUrl);

        // The hidden field renders the value the request bound, not this property, while the bound value is in the model state: drop
        // it, so the page carries the checked URL and never echoes the raw one.
        ModelState.Remove(nameof(returnUrl));
        await ShowRememberedCodeAsync();
    }

    /// <summary>"Forget the code": the browser drops it, and the form stays with the name that was typed.</summary>
    public IActionResult OnPostForget()
    {
        HttpContext.ForgetCompanyCode();
        ReturnUrl = PageUrls.Local(ReturnUrl);
        ModelState.Clear();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid || !AuthRateLimitChecks.IsEmailInput(Email))
        {
            return await RefuseAsync(HttpContext.T("Enter your email or user name and your password."));
        }

        if (!limits.AllowsSignIn(SignInNames.LimitKey(Email), HttpContext))
        {
            // A limiter-rejected attempt writes nothing, like the refresh limiter: the limit itself is the noise bound, so an
            // unauthenticated storm cannot grow the trail.
            AuthRateLimitChecks.MarkLimited(Response);
            return await RefuseAsync(HttpContext.T(AuthRateLimitChecks.TooMany));
        }

        var result = await accounts.PasswordSignInAsync(Email, Password, HttpContext.RememberedCompanyCode(), HttpContext.RequestAborted);
        if (result.IsFailure)
        {
            return await RefuseAsync(result.Error!.Code == "identity.email_not_confirmed"
                ? $"{HttpContext.T(result.Error)} {HttpContext.T("You can ask for a new link below.")}"
                : HttpContext.T(result.Error));
        }

        var signedIn = result.Value;
        if (signedIn.OwnPasswordTicket is { } ticket)
        {
            // Not signed in yet: the first password only leads to the page where the worker sets their own.
            HttpContext.KeepOwnPasswordTicket(ticket);
            return RedirectToPage("/Account/OwnPassword", new { returnUrl = PageUrls.Local(ReturnUrl) });
        }

        if (signedIn.CompanyCode is { } code)
        {
            HttpContext.RememberCompanyCode(code);
        }

        return Redirect(PageUrls.Local(ReturnUrl));
    }

    private async Task<PageResult> RefuseAsync(string message)
    {
        IsError = true;
        Message = message;
        await ShowRememberedCodeAsync();
        return Page();
    }

    private async Task ShowRememberedCodeAsync() =>
        RememberedCode = await accounts.RememberedCodeToShowAsync(HttpContext.RememberedCompanyCode(), HttpContext.RequestAborted);
}
