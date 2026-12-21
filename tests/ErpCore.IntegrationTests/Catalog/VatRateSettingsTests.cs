using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.IntegrationTests.Auth;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.SharedKernel;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ErpCore.IntegrationTests.Catalog;

/// <summary>
/// A company's VAT rate settings in the database (ADR-0009): the policy Sales reads merges only the current company's rows, and the
/// table itself refuses two defaults in one company, a default that is switched off, and a second row for one rate code.
/// </summary>
public sealed class VatRateSettingsTests(PostgresFixture postgres) : IAsyncLifetime, IClassFixture<PostgresFixture>
{
    private BffHarness _harness = null!;
    private TenantId _first;
    private TenantId _second;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _harness = new BffHarness(postgres);
        await _harness.InitializeAsync();
        var admin = $"vat-settings-{Guid.NewGuid():N}@example.com";
        _first = await _harness.SignUpAsync(admin, "Birinci MMC", country: "AZ", currency: "AZN");
        await _harness.ConfirmAsync(admin);
        await _harness.LoginAsync(admin);
        _second = await _harness.SignUpAsync(
            $"vat-settings-other-{Guid.NewGuid():N}@example.com", "İkinci MMC", country: "AZ", currency: "AZN");
    }

    public async ValueTask DisposeAsync() => await _harness.DisposeAsync();

    [Fact]
    public async Task A_company_without_rows_reads_every_rate_offered_and_none_as_default()
    {
        var policy = await PolicyAsync(_first);

        Assert.NotNull(policy);
        Assert.Equal(["18", "0", "zw", "np"], policy.Rates.Select(rate => rate.Code));
        Assert.All(policy.Rates, rate => Assert.True(rate.IsEnabled));
        Assert.All(policy.Rates, rate => Assert.False(rate.IsDefault));
    }

    [Fact]
    public async Task The_policy_merges_the_current_companys_rows_and_never_another_companys()
    {
        await InsertAsync(_first, "0", isEnabled: false, isDefault: false);
        await InsertAsync(_first, "18", isEnabled: true, isDefault: true);

        var first = await PolicyAsync(_first);
        Assert.NotNull(first);
        Assert.Equal(["18", "0", "zw", "np"], first.Rates.Select(rate => rate.Code));
        Assert.False(first.Rates.Single(rate => rate.Code == "0").IsEnabled);
        Assert.Equal(["18"], first.Rates.Where(rate => rate.IsDefault).Select(rate => rate.Code));

        // The second company has no rows; the first company's choice must not leak into its policy.
        var second = await PolicyAsync(_second);
        Assert.NotNull(second);
        Assert.All(second.Rates, rate => Assert.True(rate.IsEnabled));
        Assert.All(second.Rates, rate => Assert.False(rate.IsDefault));
    }

    [Fact]
    public async Task The_rates_route_returns_whether_each_rate_is_offered_and_the_default()
    {
        await InsertAsync(_first, "np", isEnabled: false, isDefault: false);
        await InsertAsync(_first, "18", isEnabled: true, isDefault: true);

        var rates = await _harness.Client.GetFromJsonAsync<JsonElement>("/api/catalog/vat-rates", Ct);

        var byCode = rates.EnumerateArray().ToDictionary(rate => rate.GetProperty("code").GetString()!);
        Assert.Equal(["18", "0", "zw", "np"], byCode.Keys);
        Assert.False(byCode["np"].GetProperty("isEnabled").GetBoolean());
        Assert.True(byCode["0"].GetProperty("isEnabled").GetBoolean());
        Assert.True(byCode["18"].GetProperty("isDefault").GetBoolean());
        Assert.False(byCode["zw"].GetProperty("isDefault").GetBoolean());
    }

    [Fact]
    public async Task A_company_cannot_have_two_default_rates()
    {
        await InsertAsync(_first, "18", isEnabled: true, isDefault: true);

        var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(_first, "0", isEnabled: true, isDefault: true));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);
        Assert.Equal("ux_vat_rate_settings_tenant_default", failure.ConstraintName);
    }

    [Fact]
    public async Task Two_companies_can_each_have_their_own_default()
    {
        await InsertAsync(_first, "18", isEnabled: true, isDefault: true);
        await InsertAsync(_second, "18", isEnabled: true, isDefault: true);

        Assert.Equal(["18"], (await PolicyAsync(_second))!.Rates.Where(rate => rate.IsDefault).Select(rate => rate.Code));
    }

    [Fact]
    public async Task Several_rates_of_one_company_can_be_offered_without_being_the_default()
    {
        await InsertAsync(_first, "18", isEnabled: true, isDefault: false);
        await InsertAsync(_first, "0", isEnabled: true, isDefault: false);
        await InsertAsync(_first, "zw", isEnabled: false, isDefault: false);

        Assert.DoesNotContain((await PolicyAsync(_first))!.Rates, rate => rate.IsDefault);
    }

    [Fact]
    public async Task A_default_rate_must_be_offered()
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(_first, "18", isEnabled: false, isDefault: true));

        Assert.Equal(PostgresErrorCodes.CheckViolation, failure.SqlState);
        Assert.Equal("ck_vat_rate_settings_default_enabled", failure.ConstraintName);
    }

    [Fact]
    public async Task A_rate_code_has_one_row_per_company()
    {
        await InsertAsync(_first, "0", isEnabled: true, isDefault: false);

        var failure = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync(_first, "0", isEnabled: false, isDefault: false));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);
        Assert.Equal("ux_vat_rate_settings_tenant_code", failure.ConstraintName);
    }

    [Fact]
    public async Task The_runtime_role_cannot_delete_a_setting()
    {
        await InsertAsync(_first, "0", isEnabled: false, isDefault: false);
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, _first, Ct);

        var failure = await Assert.ThrowsAsync<PostgresException>(
            () => TestDatabase.ExecuteAsync(app, "DELETE FROM catalog.vat_rate_settings", Ct));

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
    }

    private async Task<VatPolicy?> PolicyAsync(TenantId tenant)
    {
        // The host's own scope with the company published, exactly as a request resolves it, so the read runs under the table's
        // row-level policy.
        await using var scope = _harness.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<TenantContext>().Current = tenant;
        return await scope.ServiceProvider.GetRequiredService<IVatPolicyQuery>().GetAsync(new DateOnly(2026, 12, 11), Ct);
    }

    private async Task InsertAsync(TenantId tenant, string code, bool isEnabled, bool isDefault)
    {
        // The runtime role, with the company published: the same rights and row-level policy the application has.
        await using var app = await TestDatabase.OpenAppConnectionAsync(postgres.AppConnectionString, tenant, Ct);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO catalog.vat_rate_settings (id, tenant_id, rate_code, is_enabled, is_default, created_at, updated_at)
            VALUES (@id, @tenant, @code, @enabled, @default, now(), now())
            """,
            app);
        command.Parameters.AddWithValue("id", Guid.CreateVersion7());
        command.Parameters.AddWithValue("tenant", tenant.Value);
        command.Parameters.AddWithValue("code", code);
        command.Parameters.AddWithValue("enabled", isEnabled);
        command.Parameters.AddWithValue("default", isDefault);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
