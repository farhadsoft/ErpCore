using ErpCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ErpCore.ArchitectureTests;

internal static class ModelFactory
{
    /// <summary>Builds the EF Core model of a context without connecting to anything.</summary>
    public static IModel Build(Type contextType)
    {
        var options = (DbContextOptionsBuilder)Activator.CreateInstance(typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType))!;
        options.UseErpPostgres("Host=localhost;Database=architecture-tests", contextType);

        using var context = (DbContext)Activator.CreateInstance(contextType, options.Options)!;
        return context.GetService<IDesignTimeModel>().Model;
    }

    /// <summary>The DbContext types declared in a module's implementation assembly.</summary>
    public static IEnumerable<Type> ContextsOf(ModuleAssemblies module) =>
        module.Implementation.GetTypes().Where(t => !t.IsAbstract && typeof(DbContext).IsAssignableFrom(t));

    /// <summary>Models of every module context, the <see cref="TenantGlobalAttribute"/> ones included.</summary>
    public static IEnumerable<(ModuleAssemblies Module, Type Context, IModel Model)> AllModels() =>
        Solution.Modules
            .SelectMany(module => ContextsOf(module).Select(context => (module, context)))
            .Select(x => (x.module, x.context, Build(x.context)));

    /// <summary>Models of every module context except the <see cref="TenantGlobalAttribute"/> ones.</summary>
    public static IEnumerable<(ModuleAssemblies Module, Type Context, IModel Model)> TenantOwnedModels() =>
        AllModels().Where(x => !Attribute.IsDefined(x.Context, typeof(TenantGlobalAttribute)));
}
