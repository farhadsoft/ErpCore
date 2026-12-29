using System.Diagnostics;
using System.Globalization;
using ErpCore.Infrastructure.Auditing;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.Http;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The security events a command writes inside its own transaction: an invitation sent, accepted or revoked, and a company
/// profile or logo change, an address confirmed, a password reset or host sessions revoked. The kernel sink joins the command's open transaction, so the change and its event commit or roll back
/// together. The changes carry ids and the raw network fields only — never an address, a nonce, a token or a password.
/// </summary>
internal static class IdentityAuditEvents
{
    public static AuditRecord Invitation(string action, TenantMembership membership, Guid? actorUserId, HttpContext? http, DateTimeOffset now) =>
        new(
            "identity.invitation",
            membership.Id.Value.ToString(),
            action,
            [new AuditFieldChange("membershipId", null, membership.Id.Value.ToString()), .. AuditNetwork.Fields(http)],
            actorUserId,
            membership.TenantId.Value,
            now,
            Activity.Current?.TraceId.ToString());

    /// <summary>
    /// An account event (an address confirmed, a password reset): a global row, it belongs to no company, written in the same
    /// transaction as the account change it records.
    /// </summary>
    public static AuditRecord Account(string action, Guid userId, HttpContext? http, DateTimeOffset now) =>
        new(
            "identity.account",
            Guid.CreateVersion7().ToString(),
            action,
            AuditNetwork.Fields(http),
            userId,
            TenantId: null,
            now,
            Activity.Current?.TraceId.ToString());

    /// <summary>
    /// Host sessions ended on purpose (GH #6): <c>revoked</c> by an administrator in one company (the target is the membership id,
    /// the row belongs to that company) or <c>revoked_all</c> by the user's own password reset (the target is the user id, a global
    /// row). The changes carry the target, the number of sessions ended and the network fields of the other <c>identity.session</c>
    /// rows, never an address, a name, a token, a session id or a row key (Security T78-19).
    /// </summary>
    public static AuditRecord Session(
        string action,
        string targetField,
        Guid targetId,
        int count,
        Guid? actorUserId,
        Guid? tenantId,
        HttpContext? http,
        DateTimeOffset now) =>
        new(
            "identity.session",
            targetId.ToString(),
            action,
            [
                new AuditFieldChange(targetField, null, targetId.ToString()),
                new AuditFieldChange("count", null, count.ToString(CultureInfo.InvariantCulture)),
                .. AuditNetwork.Fields(http),
            ],
            actorUserId,
            tenantId,
            now,
            Activity.Current?.TraceId.ToString());

    /// <summary>
    /// What happens to the account of a worker without email (ERPCO-782): <c>worker_created</c>, <c>password_given</c> and
    /// <c>password_chosen</c>, a row of the company. Ids only, never a name or a password.
    /// </summary>
    public static AuditRecord Worker(string action, Guid userId, TenantId company, Guid? actorUserId, HttpContext? http, DateTimeOffset now) =>
        new(
            "identity.worker",
            userId.ToString(),
            action,
            [new AuditFieldChange("userId", null, userId.ToString()), .. AuditNetwork.Fields(http)],
            actorUserId,
            company.Value,
            now,
            Activity.Current?.TraceId.ToString());

    public static AuditRecord Company(string action, Tenant company, Guid? actorUserId, HttpContext? http, DateTimeOffset now) =>
        new(
            "identity.company",
            company.Id.Value.ToString(),
            action,
            [new AuditFieldChange("companyId", null, company.Id.Value.ToString()), .. AuditNetwork.Fields(http)],
            actorUserId,
            company.Id.Value,
            now,
            Activity.Current?.TraceId.ToString());
}
