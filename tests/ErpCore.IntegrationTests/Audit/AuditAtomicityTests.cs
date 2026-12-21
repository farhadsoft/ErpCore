using System.Net;
using ErpCore.Infrastructure.Auditing;
using ErpCore.IntegrationTests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ErpCore.IntegrationTests.Audit;

/// <summary>
/// A change and its audit entry are one unit of work: when the audit row cannot be written, the change does not happen either. The
/// business rule "if it is not in the trail it did not happen" is only worth something if it holds on the way out.
/// </summary>
public sealed class AuditAtomicityTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;

    private readonly SwitchableAuditSink _sink = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres, configureServices: services =>
        {
            services.AddSingleton(_sink);
            services.AddScoped<IAuditSink>(provider => provider.GetRequiredService<SwitchableAuditSink>());
        });
        return _harness.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_failing_audit_write_rolls_the_change_back()
    {
        var admin = $"atomic-admin-{Guid.NewGuid():N}@example.com";
        await _harness.SignUpAsync(admin, "Acme");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);

        var invited = $"atomic-user-{Guid.NewGuid():N}@example.com";
        _sink.Fail = true;
        var refused = await _harness.InviteAsync(invited, ["Sales"]);
        Assert.Equal(HttpStatusCode.InternalServerError, refused.StatusCode);

        // Nothing of the invitation exists: the audit row failed, so the membership and the user were rolled back with it.
        await using (var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct))
        {
            Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.tenant_memberships m JOIN identity.\"AspNetUsers\" u ON u.id = m.user_id WHERE u.email = '{invited}'", Ct));
            Assert.Equal(0, await TestDatabase.CountAsync(owner, $"SELECT count(*) FROM identity.\"AspNetUsers\" WHERE email = '{invited}'", Ct));
        }

        // The control: once the trail accepts writes again, the invitation goes through.
        _sink.Fail = false;
        Assert.Equal(HttpStatusCode.Created, (await _harness.InviteAsync(invited, ["Sales"])).StatusCode);
    }

    /// <summary>An audit sink a test can break: with <see cref="Fail"/> set it refuses to write, like a full disk would.</summary>
    private sealed class SwitchableAuditSink : IAuditSink
    {
        public bool Fail { get; set; }

        public Task WriteAsync(IReadOnlyList<AuditRecord> records, DbContext source, CancellationToken cancellationToken) =>
            Fail ? throw new InvalidOperationException("the audit trail is unavailable") : Task.CompletedTask;
    }
}
