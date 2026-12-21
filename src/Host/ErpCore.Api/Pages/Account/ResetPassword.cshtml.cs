using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>Sets a new password from the emailed reset link. Invitations have their own link (<see cref="AcceptInvitationModel"/>).</summary>
[EnableRateLimiting(HostRateLimiting.StrictPolicy)]
internal sealed class ResetPasswordModel(IAccountService accounts, AuthRateLimitChecks limits) : PageModel
{
    [BindProperty]
    public Guid? UserId { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string NewPassword { get; set; } = string.Empty;

    public string? Message { get; private set; }

    public bool IsError { get; private set; }

    public bool Done { get; private set; }

    public void OnGet(Guid? userId, string? code)
    {
        UserId = userId;
        Code = code;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (UserId is not { } userId)
        {
            IsError = true;
            Message = HttpContext.T("The link is incomplete.");
            return Page();
        }

        if (!limits.AllowsEmail(userId.ToString()))
        {
            AuthRateLimitChecks.MarkLimited(Response);
            IsError = true;
            Message = HttpContext.T(AuthRateLimitChecks.TooMany);
            return Page();
        }

        var result = await accounts.ResetPasswordAsync(userId, Code, NewPassword, HttpContext.RequestAborted);
        IsError = result.IsFailure;
        Done = result.IsSuccess;
        Message = result.IsFailure ? HttpContext.T(result.Error!) : HttpContext.T("The password is saved. You can sign in now.");
        return Page();
    }
}
