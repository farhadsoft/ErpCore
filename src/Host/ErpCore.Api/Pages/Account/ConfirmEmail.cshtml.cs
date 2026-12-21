using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>Follows the link of the confirmation email. An address that is already confirmed is not an error.</summary>
[EnableRateLimiting(HostRateLimiting.ConfirmPolicy)]
internal sealed class ConfirmEmailModel(IAccountService accounts) : PageModel
{
    public string Message { get; private set; } = string.Empty;

    public bool IsError { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid? userId, string? code)
    {
        if (userId is not { } id)
        {
            IsError = true;
            Message = HttpContext.T("The link is incomplete.");
            return Page();
        }

        var result = await accounts.ConfirmEmailAsync(id, code, HttpContext.RequestAborted);
        IsError = result.IsFailure;
        Message = result.IsFailure
            ? HttpContext.T(result.Error!)
            : HttpContext.T("Your email address is confirmed. You can sign in now.");
        return Page();
    }
}
