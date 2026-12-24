using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>
/// Sends a reset link to a confirmed account. The answer is the same for an unknown address, an unconfirmed one and a real one, so
/// the page cannot be used to find out who has an account.
/// </summary>
[EnableRateLimiting(HostRateLimiting.StrictPolicy)]
internal sealed class ForgotPasswordModel(IAccountService accounts, AuthRateLimitChecks limits, PublicLinks links) : PageModel
{
    [BindProperty]
    public string Email { get; set; } = string.Empty;

    public string? Message { get; private set; }

    public bool IsError { get; private set; }

    public bool Sent { get; private set; }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid || !AuthRateLimitChecks.IsEmailInput(Email))
        {
            IsError = true;
            Message = HttpContext.T("Enter your email address.");
            return Page();
        }

        if (!limits.AllowsEmail(Email))
        {
            AuthRateLimitChecks.MarkLimited(Response);
            IsError = true;
            Message = HttpContext.T(AuthRateLimitChecks.TooMany);
            return Page();
        }

        await accounts.RequestPasswordResetAsync(Email, links.For("/Account/ResetPassword"), HttpContext.Language(), HttpContext.RequestAborted);
        Sent = true;
        Message = HttpContext.T("If that address belongs to a confirmed account, a reset link is on its way.");
        return Page();
    }
}
