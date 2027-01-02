using System.Linq.Expressions;
using ErpCore.Infrastructure.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;

namespace ErpCore.Infrastructure.Persistence;

/// <summary>Tells EF what <see cref="LikePattern.Folded"/> is in SQL, in every module's context.</summary>
internal static class SearchFunctions
{
    public static void Map(ModelBuilder modelBuilder) => modelBuilder
        .HasDbFunction(typeof(LikePattern).GetMethod(nameof(LikePattern.Folded), [typeof(string)])!)
        .HasTranslation(arguments =>
        {
            // The same expression as LikePattern.FoldSql, so a column folded in a query and a stored one compare alike.
            var column = arguments[0];
            var composed = Call("normalize", [column], column);
            var mapped = Call("translate", [composed, Literal(LikePattern.SearchFrom), Literal(LikePattern.SearchTo)], column);
            var plain = Call("translate", [column, Literal("I"), Literal("i")], column);
            var isPlain = new SqlBinaryExpression(
                ExpressionType.Equal, Length("octet_length", column), Length("length", column), typeof(bool), BoolTypeMapping.Default);
            return new CaseExpression([new CaseWhenClause(isPlain, Call("lower", [plain], column))], Call("lower", [mapped], column));
        });

    private static SqlFragmentExpression Literal(string letters) => new($"'{letters}'");

    private static SqlFunctionExpression Length(string name, SqlExpression column) => new(
        name, [column], nullable: true, argumentsPropagateNullability: [true], typeof(int), IntTypeMapping.Default);

    private static SqlFunctionExpression Call(string name, SqlExpression[] arguments, SqlExpression like) => new(
        name,
        arguments,
        nullable: true,
        argumentsPropagateNullability: [.. arguments.Select(_ => true)],
        like.Type,
        like.TypeMapping);
}
