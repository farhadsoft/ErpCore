using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Identity.Domain;
using ErpCore.SharedKernel;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using OpenIddict.EntityFrameworkCore.Models;

namespace ErpCore.Modules.Identity.Infrastructure;

/// <summary>
/// Owns the PostgreSQL schema <c>identity</c>: the ASP.NET Core Identity and OpenIddict tables, which are framework-defined and
/// global, and the tenant model (companies, memberships, roles). The context is exempt from architecture rules 6 and 9 and does
/// not derive from <see cref="ModuleDbContext"/>. The tenant-owned tables in it still carry <c>tenant_id</c> and a row-level
/// security policy, created by the migration.
/// </summary>
[TenantGlobal]
internal sealed class IdentityDbContext(DbContextOptions<IdentityDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    /// <summary>One employee record per user and company; a lost race shows up as a violation of this index.</summary>
    public const string EmployeeUserIndex = "ix_employees_tenant_id_user_id";

    /// <summary>Two companies never share a sign-in code; a lost race shows up as a violation of this index.</summary>
    public const string SignInCodeIndex = "ix_tenants_sign_in_code";

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<TenantMembership> Memberships => Set<TenantMembership>();

    public DbSet<Role> TenantRoles => Set<Role>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<MembershipRole> MembershipRoles => Set<MembershipRole>();

    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<MembershipScope> MembershipScopes => Set<MembershipScope>();

    public DbSet<MembershipLocation> MembershipLocations => Set<MembershipLocation>();

    public DbSet<MembershipSellingLimit> MembershipSellingLimits => Set<MembershipSellingLimit>();

    /// <summary>The Data Protection key ring, so cookies and email tokens survive a restart and every instance shares them.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>The host's browser sessions (GH #6): the cookie names one by a random id, the row holds its protected ticket.</summary>
    public DbSet<HostSessionTicket> HostSessions => Set<HostSessionTicket>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);
        configurationBuilder.UseStronglyTypedIds(typeof(IdentityDbContext).Assembly);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema("identity");
        base.OnModelCreating(builder);

        // OpenIddict entities, keyed by Guid so they share the Identity key type.
        builder.UseOpenIddict<
            OpenIddictEntityFrameworkCoreApplication<Guid>,
            OpenIddictEntityFrameworkCoreAuthorization<Guid>,
            OpenIddictEntityFrameworkCoreScope<Guid>,
            OpenIddictEntityFrameworkCoreToken<Guid>,
            Guid>();

        builder.Entity<Tenant>(entity =>
        {
            entity.ToTable("tenants", table =>
            {
                table.HasCheckConstraint(
                    "ck_tenants_session_lifetime_hours",
                    $"session_lifetime_hours BETWEEN {Tenant.MinSessionLifetimeHours} AND {Tenant.MaxSessionLifetimeHours}");
                table.HasCheckConstraint(
                    "ck_tenants_default_payment_term_days",
                    $"default_payment_term_days BETWEEN 0 AND {Tenant.MaxDefaultPaymentTermDays}");
                table.HasCheckConstraint(
                    "ck_tenants_time_zone",
                    $"time_zone IN ({string.Join(", ", CompanyTime.Zones.Select(zone => $"'{zone}'"))})");
            });
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(200);
            entity.Property(e => e.CountryCode).HasMaxLength(2);
            entity.Property(e => e.BaseCurrency).HasMaxLength(3);
            entity.Property(e => e.TaxId).HasMaxLength(50);
            entity.Property(e => e.AddressLine1).HasMaxLength(200);
            entity.Property(e => e.AddressLine2).HasMaxLength(200);
            entity.Property(e => e.City).HasMaxLength(100);
            entity.Property(e => e.PostalCode).HasMaxLength(20);
            entity.Property(e => e.Email).HasMaxLength(254);
            entity.Property(e => e.Phone).HasMaxLength(40);
            entity.Property(e => e.LogoPath).HasMaxLength(200);
            entity.Property(e => e.LogoContentType).HasMaxLength(20);
            entity.Property(e => e.TimeZone).HasMaxLength(32);
            entity.Property(e => e.DisplayFormat).HasColumnType("jsonb");
            entity.Property(e => e.Iban).HasMaxLength(34);
            entity.Property(e => e.SecondTaxId).HasMaxLength(20);
            entity.Property(e => e.LegalForm).HasMaxLength(50);
            entity.Property(e => e.SignInCode).HasMaxLength(SignInNames.CompanyCodeLength);
            entity.HasIndex(e => e.SignInCode).IsUnique().HasDatabaseName(SignInCodeIndex);

            // The database default keeps every existing company issuing; the sentinel true lets EF send an explicit false.
            entity.Property(e => e.IssueEQaime).HasColumnName("issue_eqaime").HasDefaultValue(true).HasSentinel(true);

            // Existing companies get the one-day default; the check keeps a value written past the service inside the bounds.
            entity.Property(e => e.SessionLifetimeHours).HasDefaultValue(Tenant.DefaultSessionLifetimeHours).HasSentinel(Tenant.DefaultSessionLifetimeHours);
        });

        builder.Entity<AppUser>(entity =>
        {
            // Unique in the database too: the framework's own check reads before it writes, so two sign-ups could race past it.
            entity.HasIndex(e => e.NormalizedEmail).HasDatabaseName("EmailIndex").IsUnique();
            entity.Property(e => e.WorkerOfTenantId).HasColumnName("worker_of");
            entity.HasIndex(e => e.WorkerOfTenantId);
            entity.HasOne<Tenant>().WithMany().HasForeignKey(e => e.WorkerOfTenantId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<TenantMembership>(entity =>
        {
            entity.ToTable("tenant_memberships");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Status).HasConversion<string>().HasMaxLength(16);
            entity.HasIndex(e => new { e.UserId, e.TenantId }).IsUnique();
            entity.HasOne<AppUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Tenant>().WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Role>(entity =>
        {
            entity.ToTable("tenant_roles");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(100);
            entity.HasIndex(e => new { e.TenantId, e.Name }).IsUnique();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<RolePermission>(entity =>
        {
            entity.ToTable("tenant_role_permissions");
            entity.HasKey(e => new { e.RoleId, e.Permission });
            entity.Property(e => e.Permission).HasMaxLength(150);
            entity.HasOne<Role>().WithMany().HasForeignKey(e => e.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Employee>(entity =>
        {
            entity.ToTable("employees");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).HasMaxLength(Employee.MaxNameLength);
            entity.HasIndex(e => new { e.TenantId, e.UserId }).IsUnique().HasDatabaseName(EmployeeUserIndex);
            entity.HasOne<Tenant>().WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<AppUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<DataProtectionKey>(entity =>
        {
            entity.ToTable("data_protection_keys");
            entity.HasIndex(e => e.FriendlyName).IsUnique();
        });

        // Global: read before any company is known, so tenant_id is an ordinary column and the table has no policy.
        builder.Entity<HostSessionTicket>(entity =>
        {
            entity.ToTable("bff_sessions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasMaxLength(64);
            entity.HasIndex(e => e.ExpiresAt);
            entity.HasIndex(e => new { e.UserId, e.TenantId });
            entity.HasOne<AppUser>().WithMany().HasForeignKey(e => e.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MembershipRole>(entity =>
        {
            entity.ToTable("membership_roles");
            entity.HasKey(e => new { e.MembershipId, e.RoleId });
            entity.HasOne<TenantMembership>().WithMany().HasForeignKey(e => e.MembershipId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Role>().WithMany().HasForeignKey(e => e.RoleId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MembershipScope>(entity =>
        {
            entity.ToTable("membership_scopes");
            entity.HasKey(e => e.MembershipId);
            entity.HasOne<TenantMembership>().WithOne().HasForeignKey<MembershipScope>(e => e.MembershipId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MembershipLocation>(entity =>
        {
            entity.ToTable("membership_locations");
            entity.HasKey(e => new { e.MembershipId, e.WarehouseId });
            entity.HasOne<MembershipScope>().WithMany().HasForeignKey(e => e.MembershipId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<MembershipSellingLimit>(entity =>
        {
            entity.ToTable("membership_selling_limits", table => table.HasCheckConstraint(
                "ck_membership_selling_limits_max_discount_percent",
                "max_discount_percent BETWEEN 0 AND 100"));
            entity.HasKey(e => e.MembershipId);
            entity.Property(e => e.MaxDiscountPercent).HasPrecision(5, 2);
            entity.HasOne<TenantMembership>().WithOne().HasForeignKey<MembershipSellingLimit>(e => e.MembershipId).OnDelete(DeleteBehavior.Cascade);
        });

        // The policies (RlsSql) filter on exactly this column name; the context does not derive from ModuleDbContext, which sets it.
        foreach (var entityType in builder.Model.GetEntityTypes().Where(e => typeof(ITenantOwned).IsAssignableFrom(e.ClrType)))
        {
            entityType.FindProperty(nameof(ITenantOwned.TenantId))?.SetColumnName("tenant_id");
        }

        builder.Model.AssignKeysInTheDomain();
    }

    /// <summary>
    /// A save is one transaction, so the audit sink can join it and a failed audit row rolls the change back too (the context does not
    /// derive from <see cref="ModuleDbContext"/>, which does the same for the other modules).
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await using var transaction = Database.CurrentTransaction is null ? await Database.BeginTransactionAsync(cancellationToken) : null;
        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }
}
