using System.Linq.Expressions;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>Maps a <c>readonly record struct XId(Guid Value)</c> to a <c>uuid</c> column.</summary>
internal sealed class StronglyTypedIdConverter<TId>()
    : ValueConverter<TId, Guid>(ToProvider, FromProvider)
    where TId : struct, IStronglyTypedId
{
    private static readonly Expression<Func<TId, Guid>> ToProvider = BuildToProvider();

    private static readonly Expression<Func<Guid, TId>> FromProvider = BuildFromProvider();

    private static Expression<Func<TId, Guid>> BuildToProvider()
    {
        var id = Expression.Parameter(typeof(TId), "id");
        return Expression.Lambda<Func<TId, Guid>>(Expression.Property(id, nameof(IStronglyTypedId.Value)), id);
    }

    private static Expression<Func<Guid, TId>> BuildFromProvider()
    {
        var constructor = typeof(TId).GetConstructor([typeof(Guid)])
            ?? throw new InvalidOperationException($"{typeof(TId).Name} must declare a public constructor taking a Guid.");
        var value = Expression.Parameter(typeof(Guid), "value");
        return Expression.Lambda<Func<Guid, TId>>(Expression.New(constructor, value), value);
    }
}
