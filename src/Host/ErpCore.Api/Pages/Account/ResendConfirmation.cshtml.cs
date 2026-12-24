using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>
/// Sends a fresh confirmation link to an unconfirmed account. Like the reset page, the answer does not say whether the address
/// exists, is confirmed already or is unknown.
/// </summary>
[EnableRateLimiting(HostRateLimiting.StrictPolicy)]
internal sealed class ResendConfirmationModel(IAccountService accounts, AuthRateLimitChecks limits, PublicLinks links) : PageModel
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

        await accounts.ResendConfirmationAsync(Email, links.For("/Account/ConfirmEmail"), HttpContext.Language(), HttpContext.RequestAborted);
        Sent = true;
        Message = HttpContext.T("If that address belongs to an account that still needs confirming, a new link is on its way.");
        return Page();
    }
}
