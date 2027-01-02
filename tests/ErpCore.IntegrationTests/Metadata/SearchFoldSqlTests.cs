using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Catalog.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The database's half of the search folding (decision 179). A query folds plain text the short way (<see cref="LikePattern.FoldSql"/>),
/// and it must read as the stored columns do and as the typed text does, or a name is found in one list and not in another.
/// </summary>
public sealed class SearchFoldSqlTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static readonly string[] Texts =
    [
        "", " ", "FV/2026/00012", "INVOICE III", "50%_\\ 'x' \"y\"", "Iron I", "iI", "İI", "ıİIƏəŞşÇçÖöÜüĞğ", "MUĞAN", "Şəfəq I",
        "S\u0327o\u0308g\u0306u\u0308l I", "Łódź I", "ДОМ I", "日本 I", "a\tI\nb", "№ 7 I", "\U0001F600 I",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>In the second language the database's own <c>lower('I')</c> is "ı", so the short way must turn it first.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(" COLLATE \"tr-x-icu\"")]
    public async Task Plain_text_is_folded_the_short_way_as_a_stored_column_and_a_typed_text_are(string language)
    {
        await using var connection = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        var column = $"(t.v{language})";
        await using var command = new NpgsqlCommand(
            $"SELECT t.v, {LikePattern.FoldSql(column)}, {LikePattern.SearchSql(column)} FROM unnest(@texts) AS t(v)", connection);
        command.Parameters.AddWithValue("texts", Texts);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var read = 0;
        while (await reader.ReadAsync(Ct))
        {
            read++;
            var (text, quick, stored) = (reader.GetString(0), reader.GetString(1), reader.GetString(2));
            Assert.Equal((text, stored), (text, quick));
            Assert.Equal((text, LikePattern.SearchKey(text)), (text, quick));
        }

        Assert.Equal(Texts.Length, read);
    }

    /// <summary>
    /// Most searches go through EF, which has a translation of its own. The test database's <c>lower('I')</c> is "i" already, so only
    /// the text of the query shows that it turns the letter first too.
    /// </summary>
    [Fact]
    public async Task A_query_folds_as_the_sql_of_a_record_list_does()
    {
        var options = new DbContextOptionsBuilder<CatalogDbContext>();
        options.UseErpPostgres(postgres.MigrationsConnectionString, typeof(CatalogDbContext));
        await using var context = new CatalogDbContext(options.Options);

        var sql = context.Products.Select(product => LikePattern.Folded(product.Name)).ToQueryString();

        Assert.Contains("lower(translate(p.name, 'I', 'i'))", sql, StringComparison.Ordinal);
    }
}
