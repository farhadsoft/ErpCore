using Microsoft.EntityFrameworkCore;

namespace ErpCore.Infrastructure.Persistence;

internal sealed class ModuleMigrator<TContext> : IModuleMigrator
    where TContext : DbContext
{
    public async Task MigrateAsync(string migrationsConnectionString, CancellationToken cancellationToken)
    {
        // Owner connection, same model configuration as at runtime, but no tenant interceptor.
        var options = new DbContextOptionsBuilder<TContext>();
        options.UseErpPostgres(migrationsConnectionString, typeof(TContext));

        await using var context = (TContext)Activator.CreateInstance(typeof(TContext), options.Options)!;

        // A context without migrations has no tables yet; there is nothing to apply.
        if (!context.Database.GetMigrations().Any())
        {
            return;
        }

        // Npgsql's own 30 seconds are too few for a migration that reads a whole journal.
        context.Database.SetCommandTimeout(TimeSpan.FromMinutes(30));
        await context.Database.MigrateAsync(cancellationToken);
    }
}
