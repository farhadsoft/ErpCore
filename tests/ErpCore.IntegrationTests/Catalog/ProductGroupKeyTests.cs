using ErpCore.SharedKernel;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// The product tree's keys in the database itself, as the runtime role. A foreign key check ignores row-level security, so
/// the keys are composite over (tenant_id, id): a group of another company is refused even when the application's own check is
/// skipped. A delete of a group that still holds a product or a subgroup fails on the key names the API maps to
/// <c>catalog.group_not_empty</c> and <c>catalog.group_not_found</c>, so a write that races the delete answers a problem, not a 500.
/// </summary>
public sealed class ProductGroupKeyTests(PostgresFixture postgres) : IClassFixture<PostgresFixture>
{
    private const string ProductKey = "fk_products_product_groups_tenant_id_group_id";

    private const string ParentKey = "fk_product_groups_product_groups_tenant_id_parent_id";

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

        var product = await InsertProductAsync(asGlobex, globex, group: null);
        var moved = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
            asGlobex,
            "UPDATE catalog.products SET group_id = @group WHERE id = @id",
            ("group", acmeGroup),
            ("id", product)));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, ProductKey), (moved.SqlState, moved.ConstraintName));
    }

    [Fact]
    public async Task Deleting_a_group_that_holds_a_product_or_a_subgroup_fails_on_the_mapped_keys()
    {
        var acme = TenantId.New();
        await using var connection = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, acme, Ct);
        var withProduct = await InsertGroupAsync(connection, acme, parent: null);
        await InsertProductAsync(connection, acme, withProduct);
        var withChild = await InsertGroupAsync(connection, acme, parent: null);
        await InsertGroupAsync(connection, acme, withChild);

        var product = await Assert.ThrowsAsync<PostgresException>(() => DeleteGroupAsync(connection, withProduct));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, ProductKey), (product.SqlState, product.ConstraintName));
        var child = await Assert.ThrowsAsync<PostgresException>(() => DeleteGroupAsync(connection, withChild));
        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, ParentKey), (child.SqlState, child.ConstraintName));
    }

    private static async Task<Guid> InsertGroupAsync(NpgsqlConnection connection, TenantId tenant, Guid? parent)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            connection,
            """
            INSERT INTO catalog.product_groups (id, tenant_id, parent_id, name, version, created_at, updated_at)
            VALUES (@id, @tenant, @parent, 'Group', 1, now(), now())
            """,
            ("id", id),
            ("tenant", tenant.Value),
            ("parent", parent is { } value ? value : DBNull.Value));
        return id;
    }

    private static async Task<Guid> InsertProductAsync(NpgsqlConnection connection, TenantId tenant, Guid? group)
    {
        var id = Guid.CreateVersion7();
        await ExecuteAsync(
            connection,
            """
            INSERT INTO catalog.products
                (id, tenant_id, code, name, kind, unit_code, vat_rate_code, is_active, custom, version, created_at, updated_at, group_id)
            VALUES (@id, @tenant, @code, 'Widget', 'goods', 'C62', '23', true, '{}', 1, now(), now(), @group)
            """,
            ("id", id),
            ("tenant", tenant.Value),
            ("code", $"K-{id:N}"[..20]),
            ("group", group is { } value ? value : DBNull.Value));
        return id;
    }

    private static Task DeleteGroupAsync(NpgsqlConnection connection, Guid id) =>
        ExecuteAsync(connection, "DELETE FROM catalog.product_groups WHERE id = @id", ("id", id));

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
