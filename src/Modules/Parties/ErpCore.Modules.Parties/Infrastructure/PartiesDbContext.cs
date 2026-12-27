using ErpCore.Infrastructure.Persistence;
using ErpCore.Modules.Parties.Domain;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Parties.Infrastructure;

/// <summary>Owns the PostgreSQL schema <c>parties</c>.</summary>
internal sealed class PartiesDbContext(DbContextOptions<PartiesDbContext> options) : ModuleDbContext(options, "parties")
{
    /// <summary>The unique index that keeps one retail buyer per warehouse; the service looks for its name on a violation.</summary>
    public const string RetailWarehouseIndex = "ux_parties_tenant_retail_warehouse";

    public DbSet<Party> Parties => Set<Party>();

    public DbSet<PartyGroup> PartyGroups => Set<PartyGroup>();

    public DbSet<PartyAddress> Addresses => Set<PartyAddress>();

    public DbSet<PartyContact> Contacts => Set<PartyContact>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Party>(party =>
        {
            party.ToTable("parties", table => table.HasCheckConstraint(
                "ck_parties_retail_buyer_is_customer",
                "retail_warehouse_id IS NULL OR is_customer"));
            party.HasKey(entity => entity.Id);
            // Set by the provider for the audit trail, not stored: the personal flags live in the definition.
            party.Ignore(entity => entity.PersonalFieldNames);
            party.Property(entity => entity.Kind).HasConversion(
                kind => kind == PartyKind.Individual ? "individual" : "legal",
                text => text == "individual" ? PartyKind.Individual : PartyKind.Legal).HasMaxLength(16);
            party.Property(entity => entity.Name).HasMaxLength(200).IsRequired();
            party.Property(entity => entity.TaxId).HasMaxLength(20);
            party.Property(entity => entity.Country).HasMaxLength(2).IsRequired();
            party.Property(entity => entity.Email).HasMaxLength(254);
            party.Property(entity => entity.Phone).HasMaxLength(32);
            party.Property(entity => entity.CreditLimitAmount).HasPrecision(18, 2);
            party.Property(entity => entity.CreditLimitCurrency).HasColumnType("character(3)");
            party.Property(entity => entity.Version).IsConcurrencyToken();

            // A tax ID identifies one party per company; the partial index leaves the parties without one alone. Its name is what
            // the provider looks for on a unique violation, to answer with the existing party's id.
            party.HasIndex(entity => new { entity.TenantId, entity.Country, entity.TaxId })
                .IsUnique()
                .HasFilter("tax_id IS NOT NULL")
                .HasDatabaseName("ux_parties_tenant_country_tax_id");

            // One retail buyer per company and warehouse. No key into the inventory schema: the warehouse is checked through its contract.
            party.HasIndex(entity => new { entity.TenantId, entity.RetailWarehouseId })
                .IsUnique()
                .HasFilter("retail_warehouse_id IS NOT NULL")
                .HasDatabaseName(RetailWarehouseIndex);

            // A party may only point at a group of its own company; deleting a group that still holds one is refused. The key carries
            // tenant_id because a foreign key check ignores row-level security.
            party.HasOne<PartyGroup>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.GroupId })
                .HasPrincipalKey(entity => new { entity.TenantId, entity.Id })
                .HasConstraintName(PartyGroupKeys.PartyGroupForeignKey)
                .OnDelete(DeleteBehavior.Restrict);
        });

        // The counterparty tree: its own table, one tree for customers and suppliers.
        modelBuilder.Entity<PartyGroup>(group =>
        {
            group.ToTable("party_groups", table => table.HasCheckConstraint(
                "ck_party_groups_not_own_parent",
                "parent_id IS NULL OR parent_id <> id"));
            group.HasKey(entity => entity.Id);
            group.Property(entity => entity.Name).HasMaxLength(PartyGroup.NameMaxLength).IsRequired();
            group.Property(entity => entity.Version).IsConcurrencyToken();

            // (tenant_id, id) is the target of both tree keys, so a parent and a party's group are always of the same company.
            group.HasAlternateKey(entity => new { entity.TenantId, entity.Id }).HasName("ak_party_groups_tenant_id_id");
            group.HasOne<PartyGroup>()
                .WithMany()
                .HasForeignKey(entity => new { entity.TenantId, entity.ParentId })
                .HasPrincipalKey(entity => new { entity.TenantId, entity.Id })
                .HasConstraintName(PartyGroupKeys.ParentForeignKey)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PartyAddress>(address =>
        {
            address.ToTable("party_addresses");
            address.HasKey(entity => entity.Id);
            address.Property(entity => entity.Kind).HasConversion(
                kind => kind == PartyAddressKind.Registered ? "registered" : kind == PartyAddressKind.Delivery ? "delivery" : "billing",
                text => text == "delivery" ? PartyAddressKind.Delivery : text == "billing" ? PartyAddressKind.Billing : PartyAddressKind.Registered).HasMaxLength(16);
            address.Property(entity => entity.Line1).HasMaxLength(200).IsRequired();
            address.Property(entity => entity.Line2).HasMaxLength(200);
            address.Property(entity => entity.City).HasMaxLength(100).IsRequired();
            address.Property(entity => entity.PostalCode).HasMaxLength(20).IsRequired();
            address.Property(entity => entity.Country).HasMaxLength(2).IsRequired();
            address.HasOne<Party>().WithMany().HasForeignKey(entity => entity.PartyId);
        });

        modelBuilder.Entity<PartyContact>(contact =>
        {
            contact.ToTable("party_contacts");
            contact.HasKey(entity => entity.Id);
            contact.Property(entity => entity.Name).HasMaxLength(200).IsRequired();
            contact.Property(entity => entity.Role).HasMaxLength(100);
            contact.Property(entity => entity.Email).HasMaxLength(254);
            contact.Property(entity => entity.Phone).HasMaxLength(32);
            contact.HasOne<Party>().WithMany().HasForeignKey(entity => entity.PartyId);
        });
    }
}

internal sealed class PartiesDesignTimeFactory : ModuleDesignTimeFactory<PartiesDbContext>;

/// <summary>The names of the counterparty tree's foreign keys, which the writes map to <c>parties.group_*</c> problems.</summary>
internal static class PartyGroupKeys
{
    public const string PartyGroupForeignKey = "fk_parties_party_groups_tenant_id_group_id";

    public const string ParentForeignKey = "fk_party_groups_party_groups_tenant_id_parent_id";

    /// <summary>A write refused because one of the tree's foreign keys does not hold.</summary>
    public static bool Violated(DbUpdateException exception, string constraint) =>
        exception.InnerException is Npgsql.PostgresException
        {
            SqlState: Npgsql.PostgresErrorCodes.ForeignKeyViolation,
        } postgres
        && postgres.ConstraintName == constraint;
}
