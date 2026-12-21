using ErpCore.Infrastructure.Persistence;
using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Metadata;

/// <summary>
/// The records table as the database holds it: the runtime role may read, insert and update a company's records, never delete or
/// truncate them, and the row-level policy keeps one company's records away from another.
/// </summary>
public sealed class RecordRlsTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly string[] AllPrivileges = ["SELECT", "INSERT", "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER"];

    [Fact]
    public async Task The_runtime_role_may_read_insert_and_update_records_but_not_delete_them()
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT p FROM unnest(@all) AS p
            WHERE has_table_privilege(@role::name, 'metadata.records', p)
            ORDER BY p
            """,
            owner);
        command.Parameters.AddWithValue("all", AllPrivileges);
        command.Parameters.AddWithValue("role", PostgresFixture.AppRole);

        var granted = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            granted.Add(reader.GetString(0));
        }

        Assert.Equal(["INSERT", "SELECT", "UPDATE"], granted);
    }

    [Fact]
    public async Task A_company_sees_its_own_records_only_and_another_tenant_cannot_be_written()
    {
        var tenant = TenantId.New();
        var other = TenantId.New();
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        await InsertAsync(owner, tenant, "x_contract", """{"x_name":"Acme"}""");

        await using var asTenant = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        Assert.Equal(1, await CountAsync(asTenant));

        await using var asOther = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, other, Ct);
        Assert.Equal(0, await CountAsync(asOther));

        var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(asOther, tenant, "x_contract", """{"x_name":"Cross"}"""));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
        Assert.Contains("row-level security", failure.MessageText, StringComparison.Ordinal);

        await using var asNobody = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant: null, Ct);
        Assert.Equal(0, await CountAsync(asNobody));
    }

    private static async Task InsertAsync(NpgsqlConnection connection, TenantId tenant, string entity, string data)
    {
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO metadata.records
              (id, tenant_id, entity, data, version, created_at, updated_at, created_by, updated_by)
            VALUES (@id, @tenant, @entity, @data::jsonb, 1, now(), now(), NULL, NULL)
            """,
            connection);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("entity", entity);
        command.Parameters.AddWithValue("data", data);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> CountAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand("SELECT count(*) FROM metadata.records", connection);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }
}
