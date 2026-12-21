namespace ErpCore.Infrastructure.Persistence;

/// <summary>
/// SQL a migration runs on a <c>jsonb</c> column. Metadata-driven records are filtered by containment (<c>data @&gt; '{"x":1}'</c>),
/// which only the <c>jsonb_path_ops</c> operator class indexes, so every such column gets the same index shape.
/// </summary>
public static class JsonbSql
{
    /// <summary>A GIN index over one <c>jsonb</c> column, using the operator class that supports containment.</summary>
    public static string GinIndex(string schema, string table, string column)
    {
        RlsSql.ValidateIdentifier(schema, nameof(schema));
        RlsSql.ValidateIdentifier(table, nameof(table));
        RlsSql.ValidateIdentifier(column, nameof(column));

        return $"""CREATE INDEX "ix_{table}_{column}_gin" ON "{schema}"."{table}" USING GIN ("{column}" jsonb_path_ops);""";
    }
}
