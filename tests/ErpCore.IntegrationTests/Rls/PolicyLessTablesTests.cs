using Npgsql;

namespace ErpCore.IntegrationTests.Rls;

/// <summary>
/// Security N78-E (S4): every table that is not under row security is named, with its reason. A new table without a policy fails
/// here until it is added to an allow-list on purpose, so a policy-less table is always a reviewed decision.
/// </summary>
public sealed class PolicyLessTablesTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    /// <summary>
    /// The tables of schema <c>identity</c> without row security. Identity and OpenIddict tables are global by design
    /// (<c>[TenantGlobal]</c> on IdentityDbContext); the tenant-owned ones (memberships, roles) are under row security and so are absent.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> IdentityAllowList = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["identity.AspNetRoleClaims"] = "ASP.NET Core Identity: users and their logins are global, a user belongs to several companies; company roles live in tenant_roles",
        ["identity.AspNetRoles"] = "ASP.NET Core Identity: users and their logins are global, a user belongs to several companies; company roles live in tenant_roles",
        ["identity.AspNetUserClaims"] = "ASP.NET Core Identity: users and their logins are global, a user belongs to several companies",
        ["identity.AspNetUserLogins"] = "ASP.NET Core Identity: users and their logins are global, a user belongs to several companies",
        ["identity.AspNetUserRoles"] = "ASP.NET Core Identity: users and their logins are global, a user belongs to several companies; company roles live in tenant_roles",
        ["identity.AspNetUserTokens"] = "ASP.NET Core Identity: users and their logins are global, a user belongs to several companies",
        ["identity.AspNetUsers"] = "ASP.NET Core Identity: users and their logins are global, a user belongs to several companies",
        ["identity.OpenIddictApplications"] = "OpenIddict: clients, scopes, authorizations and tokens are global to the token server",
        ["identity.OpenIddictAuthorizations"] = "OpenIddict: clients, scopes, authorizations and tokens are global to the token server",
        ["identity.OpenIddictScopes"] = "OpenIddict: clients, scopes, authorizations and tokens are global to the token server",
        ["identity.OpenIddictTokens"] = "OpenIddict: clients, scopes, authorizations and tokens are global to the token server",
        ["identity.bff_sessions"] = "the host's server-side sessions (GH #6): read from the cookie before any company is known; "
            + "the row id is the SHA-256 of a random 256-bit session id",
        ["identity.data_protection_keys"] = "the host's Data Protection key ring: one per installation, no company",
        ["identity.tenants"] = "the companies themselves ([TenantGlobal])",
    };

    [Fact]
    public async Task The_identity_tables_without_row_security_are_exactly_the_allow_list()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);

        var actual = await TestDatabase.StringsAsync(
            owner,
            """
            SELECT n.nspname || '.' || c.relname
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'identity' AND c.relkind IN ('r', 'p') AND NOT c.relrowsecurity
            ORDER BY 1
            """,
            cancellationToken);

        var unlisted = actual.Except(IdentityAllowList.Keys).ToList();
        var stale = IdentityAllowList.Keys.Except(actual).ToList();
        Assert.True(
            unlisted.Count == 0 && stale.Count == 0,
            $"without row security but not allow-listed: [{string.Join(", ", unlisted)}]; allow-listed but under row security or gone: [{string.Join(", ", stale)}]");
    }

    [Fact]
    public async Task Every_table_with_a_tenant_id_outside_row_security_is_named_with_a_reason()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, cancellationToken);

        var actual = await TestDatabase.StringsAsync(
            owner,
            """
            SELECT n.nspname || '.' || c.relname
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r', 'p') AND NOT (c.relrowsecurity AND c.relforcerowsecurity)
              AND n.nspname NOT LIKE 'pg\_%' AND n.nspname <> 'information_schema'
              AND EXISTS (SELECT 1 FROM pg_attribute a WHERE a.attrelid = c.oid AND a.attname = 'tenant_id' AND NOT a.attisdropped)
            ORDER BY 1
            """,
            cancellationToken);

        Assert.Equal(TenantTablesTests.NotUnderRowSecurity.Keys.Order(StringComparer.Ordinal), actual);
        Assert.All(TenantTablesTests.NotUnderRowSecurity.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }
}
