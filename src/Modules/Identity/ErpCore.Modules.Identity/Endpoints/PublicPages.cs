using ErpCore.Infrastructure.Hosting;
using ErpCore.Modules.Identity.Application;
using Microsoft.Extensions.Configuration;

namespace ErpCore.Modules.Identity.Endpoints;

/// <summary>
/// The public pages an invitation links to, built on <c>Identity:PublicOrigin</c> and never on a request header: a forged host must not
/// be able to point an invitation at another site.
/// </summary>
internal sealed class PublicPages(IConfiguration configuration)
{
    public InvitationPages Invitation()
    {
        var origin = PublicOrigin.Get(configuration);
        return new InvitationPages(
            new Uri(origin, "/Account/AcceptInvitation"),
            new Uri(origin, "/Account/Invitations"));
    }
}
