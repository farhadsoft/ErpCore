using System.Text.Json;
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

        group.MapGet("/members", ListAsync).RequirePermission(IdentityPermissions.MembersRead).ScopeRefused();

        // The audit log names and filters its entries by user, so its reader gets the addresses without the member list (GH #320).
        group.MapGet("/members/names", NamesAsync).RequirePermission(AuditPermissions.EntriesRead).ScopeRefused();
        group.MapPost("/members/invitations", InviteAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();

        // Never idempotent: the stored answer would be the password.
        group.MapPost("/members/workers", CreateWorkerAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapPost("/members/{membershipId:guid}/first-password", GiveFirstPasswordAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapGet("/members/sign-in-code", SignInCodeAsync).RequirePermission(IdentityPermissions.MembersRead).ScopeRefused();
        group.MapPut("/members/{membershipId:guid}/roles", SetRolesAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapGet("/members/{membershipId:guid}/scope", GetScopeAsync).RequirePermission(IdentityPermissions.MembersRead).ScopeRefused();
        group.MapPut("/members/{membershipId:guid}/scope", SetScopeAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapGet("/members/{membershipId:guid}/selling-limit", GetSellingLimitAsync).RequirePermission(IdentityPermissions.MembersRead).ScopeRefused();
        group.MapPut("/members/{membershipId:guid}/selling-limit", SetSellingLimitAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapDelete("/members/{membershipId:guid}/selling-limit", LiftSellingLimitAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapPost("/members/{membershipId:guid}/disable", DisableAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapPost("/members/{membershipId:guid}/sessions/revoke", RevokeSessionsAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapPost("/members/{membershipId:guid}/invitation/resend", ResendAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapPost("/members/{membershipId:guid}/invitation/revoke", RevokeAsync).RequirePermission(IdentityPermissions.MembersManage).ScopeRefused();
        group.MapGet("/roles", RolesAsync).RequirePermission(IdentityPermissions.RolesRead).ScopeNotLocationData("role names and their permissions");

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
            new InviteMemberRequest(body.Email ?? string.Empty, body.Roles ?? [], body.RestrictLocations ?? false, body.WarehouseIds),
            pages.Invitation(),
            context.RequestAborted);

        return ToResult(result, created => Results.Created($"/api/identity/members/{created}", new { membershipId = created }));
    }

    private static async Task<IResult> CreateWorkerAsync(
        [FromBody] WorkerBody body,
        HttpContext context,
        [FromServices] IMemberAdmin members)
    {
        if (ActingUser(context) is not { } actingUserId)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The token does not name a user");
        }

        MemberSellingLimit? limit = null;
        if (body.SellingLimit is { } asked)
        {
            if (!TryReadLimit(asked, out var read))
            {
                return Failure(PercentNotText);
            }

            limit = read;
        }

        var result = await members.CreateWorkerAsync(
            new CreateWorkerRequest(
                body.PersonName ?? string.Empty,
                body.UserName ?? string.Empty,
                body.Roles ?? [],
                body.RestrictLocations ?? false,
                body.WarehouseIds,
                limit),
            actingUserId,
            context.RequestAborted);

        context.Response.Headers.CacheControl = "no-store";
        return ToResult(result, created => Results.Created($"/api/identity/members/{created.MembershipId}", created));
    }

    private static async Task<IResult> GiveFirstPasswordAsync(Guid membershipId, HttpContext context, [FromServices] IMemberAdmin members)
    {
        if (ActingUser(context) is not { } actingUserId)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The token does not name a user");
        }

        var result = await members.GiveFirstPasswordAsync(membershipId, actingUserId, context.RequestAborted);
        context.Response.Headers.CacheControl = "no-store";
        return ToResult(result, given => Results.Ok(given));
    }

    private static async Task<IResult> SignInCodeAsync(HttpContext context, [FromServices] IMemberAdmin members) =>
        Results.Ok(new SignInCodeResponse(await members.SignInCodeAsync(context.RequestAborted)));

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

    private static async Task<IResult> GetScopeAsync(Guid membershipId, HttpContext context, [FromServices] IMemberAdmin members) =>
        ToResult(await members.GetScopeAsync(membershipId, context.RequestAborted), scope => Results.Ok(scope));

    private static async Task<IResult> SetScopeAsync(
        Guid membershipId,
        [FromBody] ScopeBody body,
        HttpContext context,
        [FromServices] IMemberAdmin members)
    {
        if (ActingUser(context) is not { } actingUserId)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The token does not name a user");
        }

        // A body that does not say is not read as "lift the limit".
        if (body.RestrictLocations is not { } restrictLocations)
        {
            return Failure(new SharedKernel.Error("identity.scope_invalid", "Say whether the member is limited to locations."));
        }

        return ToResult(
            await members.SetScopeAsync(membershipId, restrictLocations, body.WarehouseIds ?? [], actingUserId, context.RequestAborted),
            _ => Results.NoContent());
    }

    private static async Task<IResult> GetSellingLimitAsync(Guid membershipId, HttpContext context, [FromServices] IMemberAdmin members) =>
        ToResult(await members.GetSellingLimitAsync(membershipId, context.RequestAborted), limit => Results.Ok(new SellingLimitResponse(
            limit is not null,
            limit?.PriceListId,
            limit is null ? null : SharedKernel.DecimalText.Format(limit.MaxDiscountPercent))));

    private static Task<IResult> SetSellingLimitAsync(
        Guid membershipId,
        [FromBody] SellingLimitBody body,
        HttpContext context,
        [FromServices] IMemberAdmin members)
    {
        return TryReadLimit(body, out var limit)
            ? WriteSellingLimitAsync(membershipId, limit, context, members)
            : Task.FromResult(Failure(PercentNotText));
    }

    private static readonly SharedKernel.Error PercentNotText = new("identity.max_discount_invalid", "The largest discount is a decimal string.");

    /// <summary>A limit without a discount is the strictest one: the price of the list itself is the lowest price.</summary>
    private static bool TryReadLimit(SellingLimitBody body, out MemberSellingLimit limit)
    {
        var percent = 0m;
        var read = body.MaxDiscountPercent is not { ValueKind: not JsonValueKind.Null } sent
            || (sent.ValueKind == JsonValueKind.String && SharedKernel.DecimalText.TryParse(sent.GetString(), out percent));
        limit = new MemberSellingLimit(body.PriceListId, percent);
        return read;
    }

    private static Task<IResult> LiftSellingLimitAsync(Guid membershipId, HttpContext context, [FromServices] IMemberAdmin members) =>
        WriteSellingLimitAsync(membershipId, limit: null, context, members);

    private static async Task<IResult> WriteSellingLimitAsync(
        Guid membershipId,
        MemberSellingLimit? limit,
        HttpContext context,
        IMemberAdmin members) =>
        ActingUser(context) is { } actingUserId
            ? ToResult(await members.SetSellingLimitAsync(membershipId, limit, actingUserId, context.RequestAborted), _ => Results.NoContent())
            : Results.Problem(statusCode: StatusCodes.Status403Forbidden, title: "The token does not name a user");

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
                or "identity.member_has_full_access" or "identity.user_name_taken" or "identity.member_disabled"
                or "identity.worker_limit" or "identity.worker_daily_limit" or "identity.member_changed" => StatusCodes.Status409Conflict,

            // Refused because of who the caller is, not because of the request: 403.
            "identity.cannot_grant_unheld_permission" or "identity.cannot_change_own_roles"
                or "identity.cannot_disable_self" or "identity.cannot_revoke_own_sessions" or "identity.last_admin"
                or "identity.cannot_manage_higher_member" or "identity.cannot_change_own_scope"
                or "identity.cannot_change_own_selling_limit" or "identity.cannot_reset_own_password"
                or "identity.worker_password_not_allowed" => StatusCodes.Status403Forbidden,

            // Too many invitation emails from this company, or to this address too soon.
            "identity.invitation_rate_limited" => StatusCodes.Status429TooManyRequests,

            _ => StatusCodes.Status400BadRequest,
        };

        var extensions = new Dictionary<string, object?> { ["code"] = error.Code };
        foreach (var (key, value) in error.Extensions ?? new Dictionary<string, object?>())
        {
            extensions[key] = value;
        }

        return Results.Problem(statusCode: status, title: error.Message, extensions: extensions);
    }

    internal sealed record InviteBody(
        string? Email,
        IReadOnlyList<string>? Roles,
        bool? RestrictLocations = null,
        IReadOnlyList<Guid>? WarehouseIds = null);

    internal sealed record WorkerBody(
        string? PersonName,
        string? UserName,
        IReadOnlyList<string>? Roles,
        bool? RestrictLocations = null,
        IReadOnlyList<Guid>? WarehouseIds = null,
        SellingLimitBody? SellingLimit = null);

    internal sealed record SignInCodeResponse(string? Code);

    internal sealed record ScopeBody(bool? RestrictLocations, IReadOnlyList<Guid>? WarehouseIds);

    /// <summary>A null list is the company's default one; <paramref name="MaxDiscountPercent"/> is a decimal string, 0 when left out.</summary>
    internal sealed record SellingLimitBody(Guid? PriceListId, JsonElement? MaxDiscountPercent);

    internal sealed record SellingLimitResponse(bool Limited, Guid? PriceListId, string? MaxDiscountPercent);

    internal sealed record RolesBody(IReadOnlyList<string>? Roles);
}
