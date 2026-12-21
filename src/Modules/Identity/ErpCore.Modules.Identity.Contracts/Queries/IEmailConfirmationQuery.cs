using ErpCore.SharedKernel;

namespace ErpCore.Modules.Identity.Contracts;

/// <summary>
/// Whether the two addresses a company must vouch for are confirmed: the member acting right now and the company's owner. Sending a
/// document in the company's name is the one action that leaves the system, so it is refused until both are proven.
/// </summary>
public interface IEmailConfirmationQuery
{
    /// <summary>
    /// The sender's own confirmation and the owner's, where the owner is the newest active membership the company itself created
    /// (the person who signed up, not an invitee). A missing sender or company answers <c>false</c>.
    /// </summary>
    Task<(bool Sender, bool Owner)> AreConfirmedAsync(TenantId tenantId, Guid senderUserId, CancellationToken cancellationToken);
}
