using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Identity.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace ErpCore.IntegrationTests.Identity;

/// <summary><c>AddDefaultPaymentTerm</c> (GH #74) leaves every existing company without a term, and goes down and up again.</summary>
public sealed class PaymentTermMigrationTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string Before = "20261229150000_AddPriceEditorRole";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_existing_company_has_no_term_and_the_way_down_drops_the_column()
    {
        await MigrateAsync(Before);
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await TestDatabase.ExecuteAsync(
            owner,
            $"INSERT INTO identity.tenants (id, name, country_code, base_currency, created_at) VALUES ('{Guid.CreateVersion7()}', 'Acme', 'PL', 'PLN', now())",
            Ct);

        await MigrateAsync(target: null);
        Assert.Equal(1, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM identity.tenants WHERE default_payment_term_days IS NULL", Ct));
        await TestDatabase.ExecuteAsync(owner, "UPDATE identity.tenants SET default_payment_term_days = 30", Ct);

        await MigrateAsync(Before);
        Assert.Equal(0, await TestDatabase.CountAsync(owner, Columns, Ct));
        Assert.Equal(0, await TestDatabase.CountAsync(owner, "SELECT count(*) FROM pg_constraint WHERE conname = 'ck_tenants_default_payment_term_days'", Ct));

        await MigrateAsync(target: null);
        Assert.Equal(1, await TestDatabase.CountAsync(owner, Columns, Ct));
    }

    private const string Columns =
        "SELECT count(*) FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'tenants' AND column_name = 'default_payment_term_days'";

    private async Task MigrateAsync(string? target)
    {
        var options = new DbContextOptionsBuilder<IdentityDbContext>();
        options.UseErpPostgres(postgres.MigrationsConnectionString, typeof(IdentityDbContext));

        await using var context = new IdentityDbContext(options.Options);
        await context.Database.GetService<IMigrator>().MigrateAsync(target, Ct);
    }
}
