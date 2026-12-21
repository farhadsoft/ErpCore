using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Parties;

/// <summary>
/// The counterparty tree's keys in the database itself, as the runtime role. A foreign key check ignores row-level security, so
/// the keys are composite over (tenant_id, id): a group of another company is refused even when the application's own check is
/// skipped. A delete of a group that still holds a party or a subgroup fails on the key names the API maps to
/// <c>parties.group_not_empty</c> and <c>parties.group_not_found</c>, so a write that races the delete answers a problem, not a 500.
/// </summary>
public sealed class PartyGroupKeyTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string PartyKey = "fk_parties_party_groups_tenant_id_group_id";

    private const string ParentKey = "fk_party_groups_party_groups_tenant_id_parent_id";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_row_cannot_point_at_another_companys_group()
    {
        var (acme, globex) = (TenantId.New(), TenantId.New());
        await using var asAcme = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, acme, Ct);
        var acmeGroup = await InsertGroupAsync(asAcme, acme, parent: null);

        await using var asGlobex = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, globex, Ct);
        var child = await Assert.ThrowsAsync<PostgresException>(() => InsertGroupAsync(asGlobex, globex, acmeGroup));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, ParentKey), (child.SqlState, child.ConstraintName));

        var party = await InsertPartyAsync(asGlobex, globex, group: null);
        var moved = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            asGlobex,
            "UPDATE parties.parties SET group_id = @group WHERE id = @id",
            ("group", acmeGroup),
            ("id", party)));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, PartyKey), (moved.SqlState, moved.ConstraintName));
    }

    [Fact]
    public async Task Deleting_a_group_that_holds_a_party_or_a_subgroup_fails_on_the_mapped_keys()
    {
        var acme = TenantId.New();
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, acme, Ct);
        var withParty = await InsertGroupAsync(connection, acme, parent: null);
        await InsertPartyAsync(connection, acme, withParty);
        var withChild = await InsertGroupAsync(connection, acme, parent: null);
        await InsertGroupAsync(connection, acme, withChild);

        var party = await Assert.ThrowsAsync<PostgresException>(() => DeleteGroupAsync(connection, withParty));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, PartyKey), (party.SqlState, party.ConstraintName));
        var child = await Assert.ThrowsAsync<PostgresException>(() => DeleteGroupAsync(connection, withChild));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, ParentKey), (child.SqlState, child.ConstraintName));
    }

    private static async Task<Guid> InsertGroupAsync(NpgsqlConnection connection, TenantId tenant, Guid? parent)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            connection,
            """
            INSERT INTO parties.party_groups (id, tenant_id, parent_id, name, version, created_at, updated_at)
            VALUES (@id, @tenant, @parent, 'Group', 1, now(), now())
            """,
            ("id", id),
            ("tenant", tenant.Value),
            ("parent", parent is { } value ? value : DBNull.Value));
        return id;
    }

    private static async Task<Guid> InsertPartyAsync(NpgsqlConnection connection, TenantId tenant, Guid? group)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            connection,
            """
            INSERT INTO parties.parties
                (id, tenant_id, kind, name, country, is_customer, is_supplier, is_active, custom, version, created_at, updated_at, group_id)
            VALUES (@id, @tenant, 'legal', 'Acme', 'PL', true, false, true, '{}', 1, now(), now(), @group)
            """,
            ("id", id),
            ("tenant", tenant.Value),
            ("group", group is { } value ? value : DBNull.Value));
        return id;
    }

    private static Task DeleteGroupAsync(NpgsqlConnection connection, Guid id) =>
        ExecuteAsync(connection, "DELETE FROM parties.party_groups WHERE id = @id", ("id", id));

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(Ct);
    }
}
