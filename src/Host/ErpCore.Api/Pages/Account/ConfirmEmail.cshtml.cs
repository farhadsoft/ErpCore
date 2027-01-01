using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>
/// The page behind the link of the confirmation email. Opening it confirms nothing: the address is confirmed when the password
/// chosen at sign-up is posted with the link. An address that is already confirmed is not an error.
/// </summary>
[EnableRateLimiting(HostRateLimiting.ConfirmPolicy)]
internal sealed class ConfirmEmailModel(IAccountService accounts, AuthRateLimitChecks limits) : PageModel
{
    [BindProperty]
    public Guid? UserId { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    /// <summary>The address being confirmed, when the link verifies.</summary>
    public string? Address { get; private set; }

    public string? Message { get; private set; }

    public bool IsError { get; private set; }

    public bool Done { get; private set; }

    /// <summary>Whether the page shows the password form: the link is complete and may still confirm.</summary>
    public bool AsksPassword { get; private set; }

    public async Task OnGetAsync(Guid? userId, string? code)
    {
        UserId = userId;
        Code = code;
        if (userId is null || string.IsNullOrEmpty(code))
        {
            Incomplete();
            return;
        }

        AsksPassword = true;
        await FindAddressAsync(userId.Value, code);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (UserId is not { } userId || string.IsNullOrEmpty(Code))
        {
            Incomplete();
            return Page();
        }

        // A bucket of its own, so wrong passwords here leave the password reset of the same account open.
        if (!limits.AllowsEmail("confirm\n" + userId))
        {
            AuthRateLimitChecks.MarkLimited(Response);
            IsError = true;
            AsksPassword = true;
            Message = HttpContext.T(AuthRateLimitChecks.TooMany);
            await FindAddressAsync(userId, Code);
            return Page();
        }

        var result = await accounts.ConfirmEmailAsync(userId, Code, Password ?? string.Empty, HttpContext.RequestAborted);
        IsError = result.IsFailure;
        Done = result.IsSuccess;
        AsksPassword = result.IsFailure && result.Error!.Code != "identity.invalid_token";
        Message = result.IsFailure
            ? HttpContext.T(result.Error!)
            : HttpContext.T("Your email address is confirmed. You can sign in now.");
        if (AsksPassword)
        {
            await FindAddressAsync(userId, Code);
        }

        return Page();
    }

    private async Task FindAddressAsync(Guid userId, string code) =>
        Address = await accounts.ConfirmationLinkAddressAsync(userId, code, HttpContext.RequestAborted);

    private void Incomplete()
    {
        IsError = true;
        Message = HttpContext.T("The link is incomplete.");
    }
}
