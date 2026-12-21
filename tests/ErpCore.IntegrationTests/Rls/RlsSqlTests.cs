using ErpCore.Infrastructure.Persistence;

namespace ErpCore.IntegrationTests.Rls;

/// <summary>The helpers interpolate identifiers into DDL, so what they refuse matters as much as what they emit.</summary>
public sealed class RlsSqlTests
{
    [Fact]
    public void GrantApp_rejects_a_privilege_set_it_does_not_know()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RlsSql.GrantApp("ledger", "journal_entries", (TablePrivileges)42));
    }

    [Theory]
    [InlineData("led ger", "journal_entries")]
    [InlineData("ledger", "journal_entries\"; DROP TABLE ledger.journal_entries; --")]
    public void Every_helper_rejects_a_schema_or_table_that_is_not_a_plain_identifier(string schema, string table)
    {
        Assert.Throws<ArgumentException>(() => RlsSql.EnableFor(schema, table));
        Assert.Throws<ArgumentException>(() => RlsSql.EnableForUserOrTenant(schema, table));
        Assert.Throws<ArgumentException>(() => RlsSql.GrantApp(schema, table, TablePrivileges.ReadWrite));
        Assert.Throws<ArgumentException>(() => RlsSql.PreventMutation(schema, table));
    }
}
