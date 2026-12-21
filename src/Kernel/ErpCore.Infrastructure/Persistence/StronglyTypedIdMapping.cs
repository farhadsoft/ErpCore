using System.Reflection;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>How strongly typed IDs (architecture rule 6) reach PostgreSQL: a <c>uuid</c> column, assigned by the domain.</summary>
public static class StronglyTypedIdMapping
{
    /// <summary>Maps the IDs declared in <paramref name="assembly"/>, plus <see cref="TenantId"/> from the kernel, to <c>uuid</c> columns.</summary>
    public static void UseStronglyTypedIds(this ModelConfigurationBuilder configurationBuilder, Assembly assembly)
    {
        foreach (var idType in IdTypes(assembly).Concat(IdTypes(typeof(TenantId).Assembly)))
        {
            configurationBuilder.Properties(idType)
                .HaveConversion(typeof(StronglyTypedIdConverter<>).MakeGenericType(idType));
        }
    }

    /// <summary>IDs are created by the domain (<see cref="Guid.CreateVersion7()"/>), never by the database.</summary>
    public static void AssignKeysInTheDomain(this IMutableModel model)
    {
        foreach (var entityType in model.GetEntityTypes().Where(entity => !entity.IsOwned()))
        {
            foreach (var key in entityType.FindPrimaryKey()?.Properties ?? [])
            {
                if (typeof(IStronglyTypedId).IsAssignableFrom(key.ClrType))
                {
                    key.ValueGenerated = ValueGenerated.Never;
                }
            }
        }
    }

    private static IEnumerable<Type> IdTypes(Assembly assembly) =>
        assembly.GetTypes().Where(t => t is { IsValueType: true, IsAbstract: false } && typeof(IStronglyTypedId).IsAssignableFrom(t));
}
