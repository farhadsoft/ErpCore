using ErpCore.Infrastructure.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>Tells EF what <see cref="LikePattern.Folded"/> is in SQL, in every module's context.</summary>
internal static class SearchFunctions
{
    public static void Map(ModelBuilder modelBuilder) => modelBuilder
        .HasDbFunction(typeof(LikePattern).GetMethod(nameof(LikePattern.Folded), [typeof(string)])!)
        .HasTranslation(arguments =>
        {
            // The same expression as LikePattern.SearchSql, so a column folded in a query and a stored one compare alike.
            var column = arguments[0];
            var text = column.TypeMapping;
            var composed = Call("normalize", [column], column);
            var mapped = Call("translate", [composed, Literal(LikePattern.SearchFrom), Literal(LikePattern.SearchTo)], column);
            return Call("lower", [mapped], column);
        });

    private static SqlFragmentExpression Literal(string letters) => new($"'{letters}'");

    private static SqlFunctionExpression Call(string name, SqlExpression[] arguments, SqlExpression like) => new(
        name,
        arguments,
        nullable: true,
        argumentsPropagateNullability: [.. arguments.Select(_ => true)],
        like.Type,
        like.TypeMapping);
}
