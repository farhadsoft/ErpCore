using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace ErpCore.Api.Pages;

/// <summary>
/// The invitations addressed to the signed-in user. The page belongs to the token server's own session (the identity cookie), not to
/// the SPA, because an invitation can arrive before any company was chosen.
/// </summary>
[Authorize(Policy = IdentityPolicies.ApplicationSession)]
public sealed class InvitationsModel(IAccountService accounts, IOptions<IdentityOptions> identityOptions) : PageModel
{
    public IReadOnlyList<PendingInvitation> Invitations { get; private set; } = [];

    /// <summary>The signed-in address, shown so the reader knows whose invitations these are.</summary>
    public string? Email { get; private set; }

    public string? Message { get; private set; }

    public bool IsError { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (await CurrentUserIdAsync() is not { } userId)
        {
            return Challenge(IdentityConstants.ApplicationScheme);
        }

        Invitations = await accounts.ListInvitationsAsync(userId, HttpContext.RequestAborted);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid invitationId, string? yourName)
    {
        if (await CurrentUserIdAsync() is not { } userId)
        {
            return Challenge(IdentityConstants.ApplicationScheme);
        }

        var result = await accounts.AcceptInvitationAsync(invitationId, userId, yourName, HttpContext.RequestAborted);
        IsError = result.IsFailure;
        Message = result.IsFailure
            ? HttpContext.T(result.Error!)
            : HttpContext.T("The invitation is accepted. The company is available at your next sign-in.");
        Invitations = await accounts.ListInvitationsAsync(userId, HttpContext.RequestAborted);
        return Page();
    }

    private async Task<Guid?> CurrentUserIdAsync()
    {
        var authentication = await HttpContext.AuthenticateAsync(IdentityConstants.ApplicationScheme);
        var userIdClaim = identityOptions.Value.ClaimsIdentity.UserIdClaimType;
        Email = authentication.Principal?.Identity?.Name;
        return authentication.Succeeded
            && authentication.Principal?.FindFirst(userIdClaim)?.Value is { } value
            && Guid.TryParse(value, out var userId)
                ? userId
                : null;
    }
}
