using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>Creates a company and its first administrator. The account is usable only after the emailed link is followed.</summary>
[EnableRateLimiting(HostRateLimiting.StrictPolicy)]
internal sealed class SignUpModel(IAccountService accounts, AuthRateLimitChecks limits, PublicLinks links, SignUpSwitch signUp) : PageModel
{
    [BindProperty]
    public string CompanyName { get; set; } = string.Empty;

    [BindProperty]
    public string CountryCode { get; set; } = "AZ";

    [BindProperty]
    public string BaseCurrency { get; set; } = "AZN";

    /// <summary>"yes" or "no" to "Does the company pay VAT?"; nothing is chosen beforehand (decision 181).</summary>
    [BindProperty]
    public string? VatPayer { get; set; }

    [BindProperty]
    public string? TaxId { get; set; }

    /// <summary>The person's own name, for their employee record: asked here so the app does not stop the first document to ask.</summary>
    [BindProperty]
    public string? YourName { get; set; }

    [BindProperty]
    public string Email { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    public string? Message { get; private set; }

    public bool IsError { get; private set; }

    /// <summary>The instance takes no new companies (<see cref="SignUpSwitch"/>): the page says so and shows no form.</summary>
    public bool IsClosed { get; private set; }

    /// <summary>The request is answered: the page says to check the mailbox and shows no form.</summary>
    public bool Sent { get; private set; }

    public void OnGet() => IsClosed = !signUp.IsOpen;

    public async Task<IActionResult> OnPostAsync()
    {
        if (!signUp.IsOpen)
        {
            // Closed before anything is read or sent: no account, no email, whatever the form held.
            IsClosed = true;
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return Page();
        }

        if (!ModelState.IsValid || !AuthRateLimitChecks.IsEmailInput(Email))
        {
            IsError = true;
            Message = HttpContext.T("Fill in the company and your account.");
            return Page();
        }

        if (VatPayer is not ("yes" or "no"))
        {
            IsError = true;
            Message = HttpContext.T("Answer whether the company pays VAT.");
            return Page();
        }

        if (!limits.AllowsEmail(Email))
        {
            AuthRateLimitChecks.MarkLimited(Response);
            IsError = true;
            Message = HttpContext.T(AuthRateLimitChecks.TooMany);
            return Page();
        }

        var result = await accounts.SignUpAsync(
            new SignUpRequest(CompanyName, CountryCode, BaseCurrency, TaxId, Email, Password, VatPayer == "yes", YourName),
            new SignUpLinks(
                links.For("/Account/ConfirmEmail"),
                links.For("/Account/Login"),
                links.For("/Account/ForgotPassword"),
                HttpContext.Language()),
            HttpContext.RequestAborted);

        // A taken address answers like a new one: the account's owner is emailed instead of being announced here.
        if (result.IsFailure && result.Error!.Code != "identity.email_taken")
        {
            IsError = true;
            Message = HttpContext.T(result.Error!);
            return Page();
        }

        Sent = true;
        Message = HttpContext.T("Check your email: the message holds the link that activates the account.");
        return Page();
    }
}
