using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Audit.Contracts;
using ErpCore.Modules.Identity.Application;
using ErpCore.Modules.Identity.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace ErpCore.Modules.Identity.Endpoints;

/// <summary>
/// The company's members and roles. Every endpoint needs a permission, and every one of them answers 404 for something outside the
/// current company, so a foreign id says nothing.
/// </summary>
internal static class MemberEndpoints
{
    public static RouteGroupBuilder MapMembers(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);

        group.MapGet("/members", ListAsync).RequirePermission(IdentityPermissions.MembersRead);

        // The audit log names and filters its entries by user, so its reader gets the addresses without the member list (GH #320).
        group.MapGet("/members/names", NamesAsync).RequirePermission(AuditPermissions.EntriesRead);
        group.MapPost("/members/invitations", InviteAsync).RequirePermission(IdentityPermissions.MembersManage);
        group.MapPut("/members/{membershipId:guid}/roles", SetRolesAsync).RequirePermission(IdentityPermissions.MembersManage);
        group.MapPost("/members/{membershipId:guid}/disable", DisableAsync).RequirePermission(IdentityPermissions.MembersManage);
        group.MapPost("/members/{membershipId:guid}/sessions/revoke", RevokeSessionsAsync).RequirePermission(IdentityPermissions.MembersManage);
        group.MapPost("/members/{membershipId:guid}/invitation/resend", ResendAsync).RequirePermission(IdentityPermissions.MembersManage);
        group.MapPost("/members/{membershipId:guid}/invitation/revoke", RevokeAsync).RequirePermission(IdentityPermissions.MembersManage);
        group.MapGet("/roles", RolesAsync).RequirePermission(IdentityPermissions.RolesRead);

        return group;
    }

    private static async Task<IResult> ListAsync([FromServices] IMemberAdmin members, CancellationToken cancellationToken) =>
        Results.Ok(await members.ListAsync(cancellationToken));

    private static async Task<IResult> NamesAsync([FromServices] IMemberAdmin members, CancellationToken cancellationToken) =>
        Results.Ok(await members.NamesAsync(cancellationToken));

    private static async Task<IResult> InviteAsync(
        [FromBody] InviteBody body,
        HttpContext context,
        [FromServices] IMemberAdmin members,
        [FromServices] PublicPages pages)
    {
        var result = await members.InviteAsync(
            new InviteMemberRequest(body.Email ?? string.Empty, body.Roles ?? []),
            pages.Invitation(),
            context.RequestAborted);

        return ToResult(result, created => Results.Created($"/api/identity/members/{created}", new { membershipId = created }));
    }

    private static async Task<IResult> SetRolesAsync(
        Guid membershipId,
        [FromBody] RolesBody body,
        HttpContext context,
        [FromServices] IMemberAdmin members)
    {
        if (ActingUser(context) is not { } actingUserId)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The token does not name a user");
        }

        return ToResult(
            await members.SetRolesAsync(membershipId, body.Roles ?? [], actingUserId, context.RequestAborted),
            _ => Results.NoContent());
    }

    private static async Task<IResult> DisableAsync(
        Guid membershipId,
        HttpContext context,
        [FromServices] IMemberAdmin members)
    {
        if (ActingUser(context) is not { } actingUserId)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The token does not name a user");
        }

        return ToResult(await members.DisableAsync(membershipId, actingUserId, context.RequestAborted), _ => Results.NoContent());
    }

    /// <summary>Ends the member's signed-in sessions in this company at once (GH #6); their other companies are untouched.</summary>
    private static async Task<IResult> RevokeSessionsAsync(
        Guid membershipId,
        HttpContext context,
        [FromServices] IMemberAdmin members)
    {
        if (ActingUser(context) is not { } actingUserId)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The token does not name a user");
        }

        return ToResult(await members.RevokeSessionsAsync(membershipId, actingUserId, context.RequestAborted), _ => Results.NoContent());
    }

    private static async Task<IResult> ResendAsync(
        Guid membershipId,
        HttpContext context,
        [FromServices] IMemberAdmin members,
        [FromServices] PublicPages pages) =>
        ToResult(await members.ResendInvitationAsync(membershipId, pages.Invitation(), context.RequestAborted), _ => Results.NoContent());

    private static async Task<IResult> RevokeAsync(Guid membershipId, HttpContext context, [FromServices] IMemberAdmin members) =>
        ToResult(await members.RevokeInvitationAsync(membershipId, context.RequestAborted), _ => Results.NoContent());

    private static Guid? ActingUser(HttpContext context) =>
        Guid.TryParse(context.User.FindFirst(ErpClaims.Subject)?.Value, out var userId) ? userId : null;

    private static async Task<IResult> RolesAsync([FromServices] IMemberAdmin members, CancellationToken cancellationToken) =>
        Results.Ok(await members.RolesAsync(cancellationToken));

    /// <summary>A business failure is a problem; 404 for a missing member or role would confirm nothing, so both are 400/409 as declared.</summary>
    private static IResult ToResult<T>(SharedKernel.Result<T> result, Func<T, IResult> onSuccess) =>
        result.IsSuccess ? onSuccess(result.Value) : Failure(result.Error!);

    private static IResult ToResult(SharedKernel.Result result, Func<SharedKernel.Result, IResult> onSuccess) =>
        result.IsSuccess ? onSuccess(result) : Failure(result.Error!);

    private static IResult Failure(SharedKernel.Error error)
    {
        var status = error.Code switch
        {
            // A foreign id says nothing about whether it exists: 404, like a missing one.
            "identity.member_not_found" or "identity.invitation_not_found" => StatusCodes.Status404NotFound,
            "identity.member_exists" or "identity.invitation_pending" or "identity.invitation_not_pending" or "identity.invitation_revoked"
                => StatusCodes.Status409Conflict,

            // Refused because of who the caller is, not because of the request: 403.
            "identity.cannot_grant_unheld_permission" or "identity.cannot_change_own_roles"
                or "identity.cannot_disable_self" or "identity.cannot_revoke_own_sessions" or "identity.last_admin"
                or "identity.cannot_manage_higher_member" => StatusCodes.Status403Forbidden,

            // Too many invitation emails from this company, or to this address too soon.
            "identity.invitation_rate_limited" => StatusCodes.Status429TooManyRequests,

            _ => StatusCodes.Status400BadRequest,
        };

        return Results.Problem(
            statusCode: status,
            title: error.Message,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code });
    }

    internal sealed record InviteBody(string? Email, IReadOnlyList<string>? Roles);

    internal sealed record RolesBody(IReadOnlyList<string>? Roles);
}
