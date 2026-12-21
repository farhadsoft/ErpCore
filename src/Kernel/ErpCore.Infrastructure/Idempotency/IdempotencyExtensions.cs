using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ErpCore.Infrastructure.Idempotency;

/// <summary>Wires a module's key table: its store, its sweeper, and the recorder and lock its keyed routes share.</summary>
public static class IdempotencyExtensions
{
    public static IServiceCollection AddIdempotency<TContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        string module,
        string schema)
        where TContext : DbContext, IIdempotencyDbContext
    {
        services.TryAddScoped<IdempotencyRecorder>();
        services.TryAddScoped<IIdempotencyRecorder>(provider => provider.GetRequiredService<IdempotencyRecorder>());
        services.TryAddSingleton<IIdempotencyLock, IdempotencyLock>();
        services.AddKeyedScoped<IIdempotencyStore>(
            module,
            (provider, _) => ActivatorUtilities.CreateInstance<IdempotencyStore<TContext>>(provider, module));
        services.AddSingleton<IExpiredIdempotencySweeper>(new IdempotencySweeper(
            schema,
            configuration.GetConnectionString(ConnectionStringNames.Runtime)?.WithMaximumPoolSize(configuration)));
        services.AddHostedService<IdempotencySweepService>();
        return services;
    }

    /// <summary>The table and its unique key index; a module's own ConfigureModel calls this inside its entity block.</summary>
    public static ModelBuilder MapIdempotencyKeys(this ModelBuilder modelBuilder, string table)
    {
        modelBuilder.Entity<IdempotencyEntry>(entry =>
        {
            entry.ToTable(table);
            entry.HasKey(entity => entity.Id);

            // The id lives in this assembly, not the module's, so the module's own strongly-typed-id convention does not see it.
            entry.Property(entity => entity.Id).HasConversion(
                id => id.Value,
                value => new IdempotencyEntryId(value));
            entry.Property(entity => entity.Key).HasMaxLength(200).IsRequired();
            entry.Property(entity => entity.Endpoint).HasMaxLength(300).IsRequired();
            entry.Property(entity => entity.Body).HasColumnType("text");
            entry.HasIndex(entity => new { entity.TenantId, entity.Key, entity.Endpoint })
                .IsUnique()
                .HasDatabaseName($"ux_{table}_tenant_key_endpoint");
            entry.HasIndex(entity => entity.CreatedAt);
        });

        return modelBuilder;
    }
}
