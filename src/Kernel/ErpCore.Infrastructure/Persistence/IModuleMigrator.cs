namespace ErpCore.Infrastructure.Persistence;

/// <summary>Applies the EF Core migrations of one module DbContext. Registered by <see cref="ModuleDbContextExtensions.AddModuleDbContext{TContext}"/>.</summary>
public interface IModuleMigrator
{
    Task MigrateAsync(string migrationsConnectionString, CancellationToken cancellationToken);
}
