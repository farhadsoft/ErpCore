using Microsoft.EntityFrameworkCore;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// Base class of every module DbContext: one PostgreSQL schema per module (architecture rule 2), strongly typed IDs
/// stored as <c>uuid</c> (rule 6) and tenant-owned tables mapped to a <c>tenant_id</c> column (rule 9).
/// Derived contexts configure their model in <see cref="ConfigureModel"/>.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options, string schema) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.UseStronglyTypedIds(GetType().Assembly);

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(schema);
        SearchFunctions.Map(modelBuilder);
        ConfigureModel(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes().Where(e => !e.IsOwned()))
        {
            if (typeof(ITenantOwned).IsAssignableFrom(entityType.ClrType))
            {
                // The RLS policy (RlsSql.EnableFor) filters on exactly this column name.
                entityType.FindProperty(nameof(ITenantOwned.TenantId))?.SetColumnName("tenant_id");
            }

            if (typeof(ICustomFields).IsAssignableFrom(entityType.ClrType)
                && entityType.FindProperty(nameof(ICustomFields.Custom)) is { } custom)
            {
                // One shape for every table a company may add fields to: jsonb, never null, and the GIN index a migration adds
                // (JsonbSql.GinIndex) names the same column.
                custom.SetColumnName("custom");
                custom.SetColumnType("jsonb");
                custom.SetDefaultValueSql("'{}'::jsonb");
                custom.IsNullable = false;
            }
        }

        modelBuilder.Model.AssignKeysInTheDomain();
    }

    protected virtual void ConfigureModel(ModelBuilder modelBuilder)
    {
    }

    /// <summary>
    /// A save that changes data is always one transaction, so the audit sink can join it and a failed audit row rolls the change back
    /// too. A caller that already opened a transaction keeps it; nothing here ever commits that one.
    /// </summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        using var transaction = Database.CurrentTransaction is null ? Database.BeginTransaction() : null;
        var result = base.SaveChanges(acceptAllChangesOnSuccess);
        transaction?.Commit();
        return result;
    }

    /// <summary>The same, asynchronously; see <see cref="SaveChanges(bool)"/>.</summary>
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
