using System.Globalization;
using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>
/// A worker's first sign-in (ERPCO-782): their own password, before any session exists. The sign-in page leads here with a
/// ticket in a cookie; without a good ticket the page only says to sign in again.
/// </summary>
[EnableRateLimiting(HostRateLimiting.SignInPolicy)]
internal sealed class OwnPasswordModel(IAccountService accounts) : PageModel
{
    [BindProperty]
    public string NewPassword { get; set; } = string.Empty;

    [BindProperty]
    public string? ReturnUrl { get; set; }

    /// <summary>The worker's user name; null when the step is over and there is no form to show.</summary>
    public string? Name { get; private set; }

    public string? Message { get; private set; }

    /// <summary>Everything wrong with the offered password, all at once.</summary>
    public IReadOnlyList<string> Faults { get; private set; } = [];

    public async Task OnGetAsync(string? returnUrl)
    {
        ReturnUrl = PageUrls.Local(returnUrl);
        ModelState.Remove(nameof(returnUrl));
        Name = await accounts.OwnPasswordNameAsync(HttpContext.OwnPasswordTicket(), HttpContext.RequestAborted);
        if (Name is null)
        {
            Message = HttpContext.T("This step is not valid any more. Sign in again with the first password.");
        }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        // An empty field is bound as null: it is a password of no characters, and the faults say so.
        var password = NewPassword ?? string.Empty;
        var result = await accounts.ChooseOwnPasswordAsync(HttpContext.OwnPasswordTicket(), password, HttpContext.RequestAborted);
        if (result.IsFailure)
        {
            HttpContext.DropOwnPasswordTicket();
            Message = HttpContext.T(result.Error!);
            return Page();
        }

        var outcome = result.Value;
        if (outcome.Faults.Count > 0)
        {
            Name = outcome.Name;
            Faults = [.. outcome.Faults.Select(fault => Describe(fault, password.Length, SignInNames.NamePart(outcome.Name)))];
            return Page();
        }

        HttpContext.DropOwnPasswordTicket();
        if (outcome.CompanyCode is { } code)
        {
            HttpContext.RememberCompanyCode(code);
        }

        return Redirect(PageUrls.Local(ReturnUrl));
    }

    private string Describe(PasswordFault fault, int length, string name) => fault switch
    {
        PasswordFault.TooShort => string.Format(
            CultureInfo.InvariantCulture,
            HttpContext.T("New password: it has {0} characters, at least 10 are needed. Type a longer one."),
            length),
        PasswordFault.TooLong => HttpContext.T("New password: it has more than 128 characters. Type a shorter one."),
        PasswordFault.ContainsName => string.Format(
            CultureInfo.InvariantCulture,
            HttpContext.T("New password: it contains your name ({0}). Leave the name out."),
            name),
        PasswordFault.Common => HttpContext.T("New password: it is too common. Type another."),
        PasswordFault.SameAsFirst => HttpContext.T("New password: same as the first one. Type another."),
        _ => throw new InvalidOperationException($"Unknown password fault {fault}."),
    };
}
