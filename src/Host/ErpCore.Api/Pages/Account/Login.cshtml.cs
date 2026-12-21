using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>
/// The token server's sign-in page. It is reached only through <c>/connect/authorize</c>, which sends the user here and back;
/// the SPA never posts to it.
/// </summary>
[EnableRateLimiting(HostRateLimiting.StrictPolicy)]
internal sealed class LoginModel(IAccountService accounts, AuthRateLimitChecks limits) : PageModel
{
    [BindProperty]
    public string Email { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    [BindProperty]
    public string? ReturnUrl { get; set; }

    public string? Message { get; private set; }

    public bool IsError { get; private set; }

    public void OnGet(string? returnUrl)
    {
        ReturnUrl = PageUrls.Local(returnUrl);

        // The hidden field renders the value the request bound, not this property, while the bound value is in the model state: drop
        // it, so the page carries the checked URL and never echoes the raw one.
        ModelState.Remove(nameof(returnUrl));
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid || !AuthRateLimitChecks.IsEmailInput(Email))
        {
            IsError = true;
            Message = HttpContext.T("Enter your email address and password.");
            return Page();
        }

        if (!limits.AllowsSignIn(Email, HttpContext))
        {
            // A limiter-rejected attempt writes nothing, like the refresh limiter: the limit itself is the noise bound, so an
            // unauthenticated storm cannot grow the trail.
            AuthRateLimitChecks.MarkLimited(Response);
            IsError = true;
            Message = HttpContext.T(AuthRateLimitChecks.TooMany);
            return Page();
        }

        var result = await accounts.PasswordSignInAsync(Email, Password, HttpContext.RequestAborted);
        if (result.IsFailure)
        {
            IsError = true;
            Message = result.Error!.Code == "identity.email_not_confirmed"
                ? $"{HttpContext.T(result.Error)} {HttpContext.T("You can ask for a new link below.")}"
                : HttpContext.T(result.Error);
            return Page();
        }

        return Redirect(PageUrls.Local(ReturnUrl));
    }
}
