using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// Lets <c>dotnet ef migrations add</c> create a module context without starting the host or reaching a database. Derive one
/// internal factory per module context that owns migrations:
/// <c>internal sealed class NumberingDesignTimeFactory : ModuleDesignTimeFactory&lt;NumberingDbContext&gt;;</c>
/// </summary>
public abstract class ModuleDesignTimeFactory<TContext> : IDesignTimeDbContextFactory<TContext>
    where TContext : DbContext
{
    public TContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TContext>();
        options.UseErpPostgres("Host=localhost;Database=erpcore-design-time", typeof(TContext));
        return (TContext)Activator.CreateInstance(typeof(TContext), options.Options)!;
    }
}
