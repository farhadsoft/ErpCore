using ErpCore.Api.Hosting;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace ErpCore.Api.Pages;

/// <summary>
/// The emailed link of an invitation to somebody without a password: one form sets the password, confirms the address and accepts the
/// invitation. Every reason the link cannot be used gets the same page with no form, so the link says nothing about the invitation
/// behind it; a signed-in user sees the specific reason on the invitations page instead.
/// </summary>
[EnableRateLimiting(HostRateLimiting.StrictPolicy)]
internal sealed class AcceptInvitationModel(IAccountService accounts, AuthRateLimitChecks limits) : PageModel
{
    private const string LinkInvalidCode = "identity.invitation_link_invalid";

    [BindProperty]
    public Guid? UserId { get; set; }

    [BindProperty]
    public Guid? MembershipId { get; set; }

    [BindProperty]
    public string? Code { get; set; }

    [BindProperty]
    public string? YourName { get; set; }

    [BindProperty]
    public string NewPassword { get; set; } = string.Empty;

    /// <summary>What a live link stands for; null for one that cannot be used, and then the page names nothing.</summary>
    public InvitationLinkDetails? Invitation { get; private set; }

    public string? Message { get; private set; }

    public bool IsError { get; private set; }

    /// <summary>The form is gone: the invitation is accepted, or the link is dead.</summary>
    public bool Finished { get; private set; }

    /// <summary>
    /// The token is in the address of this page, GET and POST alike: a link or a resource reached from it must not carry that address
    /// to another site in its <c>Referer</c>.
    /// </summary>
    public override void OnPageHandlerExecuting(PageHandlerExecutingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.HttpContext.Response.Headers["Referrer-Policy"] = "no-referrer";
    }

    public async Task OnGetAsync(Guid? userId, Guid? membershipId, string? code)
    {
        UserId = userId;
        MembershipId = membershipId;
        Code = code;
        if (userId is { } user && membershipId is { } membership)
        {
            Invitation = await accounts.DescribeInvitationLinkAsync(user, membership, code, HttpContext.RequestAborted);
        }
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (UserId is not { } userId || MembershipId is not { } membershipId)
        {
            return LinkInvalid(HttpContext.T("This link is no longer valid. Ask for a new invitation."));
        }

        if (!limits.AllowsEmail(userId.ToString()))
        {
            AuthRateLimitChecks.MarkLimited(Response);
            IsError = true;
            Message = HttpContext.T(AuthRateLimitChecks.TooMany);
            return Page();
        }

        var result = await accounts.AcceptInvitationWithPasswordAsync(userId, membershipId, Code, NewPassword, YourName, HttpContext.RequestAborted);
        if (result.IsSuccess)
        {
            Finished = true;
            Message = HttpContext.T("Your password is saved and you have joined the company.");
            return Page();
        }

        if (result.Error!.Code == LinkInvalidCode)
        {
            return LinkInvalid(HttpContext.T(result.Error));
        }

        IsError = true;
        Message = HttpContext.T(result.Error);
        Invitation = await accounts.DescribeInvitationLinkAsync(userId, membershipId, Code, HttpContext.RequestAborted);
        return Page();
    }

    /// <summary>One page for every dead link: no form and none of the posted values, so two dead links answer byte for byte alike.</summary>
    private PageResult LinkInvalid(string message)
    {
        Finished = true;
        IsError = true;
        Message = message;
        UserId = null;
        MembershipId = null;
        Code = null;
        return Page();
    }
}
