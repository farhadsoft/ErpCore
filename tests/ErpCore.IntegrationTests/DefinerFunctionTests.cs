namespace ErpCore.IntegrationTests;

/// <summary>A <c>SECURITY DEFINER</c> function runs with its owner's rights, so what its names resolve to must be fixed.</summary>
public sealed class DefinerFunctionTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    /// <summary>A search path that does not name <c>pg_temp</c> searches the caller's temporary tables first (ERPCO-915).</summary>
    [Fact]
    public async Task Every_definer_function_searches_temporary_tables_last()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, ct);

        var functions = await TestDatabase.StringsAsync(
            owner,
            """
            SELECT n.nspname || '.' || p.proname || ' | ' || coalesce(array_to_string(p.proconfig, ';'), '')
            FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE p.prosecdef AND n.nspname NOT IN ('pg_catalog', 'information_schema')
            ORDER BY 1
            """,
            ct);

        Assert.Contains(functions, function => function.StartsWith("sales.instance_sends_since |", StringComparison.Ordinal));
        Assert.DoesNotContain(
            functions,
            function => !function.Contains("search_path=", StringComparison.Ordinal) || !function.EndsWith(", pg_temp", StringComparison.Ordinal));
    }
}
