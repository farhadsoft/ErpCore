using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Reads two flags from the Identity tables. The owner is the active membership with no inviter: the account that signed the company
/// up. An invited administrator is a member, not the owner, so the company's own address is what backs a sent document.
/// <para>
/// A worker without email (ERPCO-782) has no address to confirm and counts as a confirmed sender: an administrator of the company
/// made the account. The owner's confirmation is still required. A worker's inviter is that administrator, so never the owner.
/// </para>
/// </summary>
internal sealed class EmailConfirmationQuery(IdentityDbContext db) : IEmailConfirmationQuery
{
    public async Task<(bool Sender, bool Owner)> AreConfirmedAsync(
        TenantId tenantId,
        Guid senderUserId,
        CancellationToken cancellationToken)
    {
        var sender = await db.Users.AsNoTracking()
            .Where(user => user.Id == senderUserId)
            .Select(user => user.EmailConfirmed || user.WorkerOfTenantId != null)
            .FirstOrDefaultAsync(cancellationToken);

        var owner = await db.Memberships.AsNoTracking()
            .Where(membership => membership.TenantId == tenantId
                && membership.Status == MembershipStatus.Active
                && membership.InvitedByUserId == null)
            .Join(db.Users, membership => membership.UserId, user => user.Id, (_, user) => user.EmailConfirmed)
            .FirstOrDefaultAsync(cancellationToken);

        return (sender, owner);
    }
}
