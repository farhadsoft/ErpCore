using System.Globalization;
using ErpCore.Modules.Identity.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// The token of an invitation link, for a user who has no password yet. Its Data Protection purpose is <see cref="ProviderName"/>, so a password
/// reset token never verifies as an invitation token or the other way round, and its token purpose (<see cref="Purpose"/>) binds it to one
/// membership, that membership's nonce and its expiry: sending the invitation again or revoking it ends every earlier link without
/// touching the user's security stamp, which would sign them out of their other companies. Setting the first password does change the
/// stamp, so a link works once. The lifespan is the invitation's (<c>Identity:Invitations:ExpiryDays</c>); the invitation's own
/// expiry, on the database's clock, is checked again when the link is used.
/// </summary>
internal sealed class InvitationTokenProvider(
    IDataProtectionProvider dataProtectionProvider,
    IOptions<InvitationTokenProviderOptions> options,
    ILogger<DataProtectorTokenProvider<AppUser>> logger)
    : DataProtectorTokenProvider<AppUser>(dataProtectionProvider, options, logger)
{
    public const string ProviderName = "Invitation";

    /// <summary>What a link is bound to. A revoked invitation has no nonce, so no token ever matches it.</summary>
    public static string Purpose(TenantMembership membership)
    {
        ArgumentNullException.ThrowIfNull(membership);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"invitation:{membership.Id.Value}:{(membership.InvitationNonce is { } nonce ? Convert.ToBase64String(nonce) : string.Empty)}:{membership.ExpiresAt?.UtcTicks}");
    }
}

/// <summary>The options of <see cref="InvitationTokenProvider"/>: its own protector name and the invitation's lifespan.</summary>
internal sealed class InvitationTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public InvitationTokenProviderOptions()
    {
        Name = InvitationTokenProvider.ProviderName;
    }
}
