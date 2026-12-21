using ErpCore.Infrastructure.Auditing;
using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Identity.Domain;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Identity.Tests;

/// <summary>
/// A host session row holds a refresh token and changes on every sign-in and refresh: it never reaches the audit trail. The kernel
/// names the type by its full name (it cannot reference this module), so this test also pins that name to the real type.
/// </summary>
public sealed class HostSessionAuditTests
{
    [Fact]
    public void A_host_session_row_is_never_collected_while_a_company_in_the_same_save_is()
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        options.UseErpPostgres("Host=localhost;Database=capture", typeof(IdentityDbContext));
        using var context = new IdentityDbContext(options.Options);
        var now = DateTimeOffset.UtcNow;
        context.Add(new HostSessionTicket(new string('a', 64), Guid.CreateVersion7(), tenantId: null, [1, 2, 3], now, now, now.AddHours(24), now.AddHours(8), tokenExpiresAt: null));
        context.Add(new Tenant(ErpCore.SharedKernel.TenantId.New(), "Acme", "PL", "PLN", taxId: null, now));

        var records = AuditCapture.Collect([.. context.ChangeTracker.Entries()], userId: null, now, correlationId: null);

        Assert.DoesNotContain(records, record => record.EntityType == nameof(HostSessionTicket));
        Assert.Contains(records, record => record.EntityType == nameof(Tenant));
    }
}
