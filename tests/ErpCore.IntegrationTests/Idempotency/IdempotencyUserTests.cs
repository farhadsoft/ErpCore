using System.Net;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.IntegrationTests.Sales;
using ErpCore.Modules.Payments.Infrastructure;

namespace ErpCore.IntegrationTests.Idempotency;

/// <summary>
/// A remembered answer is its user's (ERPCO-595): another member who repeats the key, with the route's permission, is told the key is
/// used, gets nothing of the stored answer and runs nothing. The second member here may not see costs.
/// </summary>
public sealed class IdempotencyUserTests(PostgresFixture postgres, IdempotencyHost host)
    : IAsyncLifetime, IClassFixture<IdempotencyHost>, IClassFixture<PostgresFixture>
{
    private SalesHarness _company = null!;

    private RouteWorld _world = null!;

    public static TheoryData<string> Routes => IdempotentRoutes.Names;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _company = await host.OpenCompanyAsync(postgres);
        _world = new RouteWorld(_company);
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Another_user_of_the_key_gets_no_answer_and_runs_nothing(string name)
    {
        var route = IdempotentRoutes.Named(name);
        var call = await route.Prepare(_world);

        // Paying a supplier asks for the right to see costs; without it the member is refused before the key is looked at.
        using var other = name is "supplier-payments"
            ? await OtherMember.WithCostsAsync(_company)
            : await OtherMember.WithoutCostsAsync(_company);
        var key = Guid.NewGuid().ToString();
        var first = await IdempotentRoutes.SendAsync(_company, call, key);
        Assert.Equal(route.Success, first.StatusCode);
        var answer = await first.Content.ReadAsStringAsync(Ct);
        if (name is "receipts" or "opening-stock-cancel")
        {
            // What the other member must not see is in the stored answer.
            Assert.Contains("unitCost", answer, StringComparison.Ordinal);
        }

        var effect = await call.Effect();

        var foreign = await IdempotentRoutes.SendAsync(other.Client, call, key);

        await AssertKeyUsedAsync(foreign);
        Assert.Equal(effect, await call.Effect());

        var repeat = await IdempotentRoutes.SendAsync(_company, call, key);

        Assert.Equal(route.Success, repeat.StatusCode);
        Assert.Equal("true", Assert.Single(repeat.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(answer, await repeat.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_stored_refusal_is_its_users_too()
    {
        var (call, key) = (await PaymentAsync("100.00"), Guid.NewGuid().ToString());
        using var other = await OtherMember.WithoutCostsAsync(_company);
        var refused = await IdempotentRoutes.SendAsync(_company, call, key);
        var first = await refused.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.DoesNotContain("idempotency.", first);

        await AssertKeyUsedAsync(await IdempotentRoutes.SendAsync(other.Client, call, key));

        var repeat = await IdempotentRoutes.SendAsync(_company, call, key);
        Assert.Equal("true", Assert.Single(repeat.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        Assert.Equal(first, await repeat.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_row_written_before_rows_named_a_user_replays_as_it_did()
    {
        var (call, key) = (await PaymentAsync("10.00"), Guid.NewGuid().ToString());
        using var other = await OtherMember.WithoutCostsAsync(_company);
        Assert.Equal(HttpStatusCode.Created, (await IdempotentRoutes.SendAsync(_company, call, key)).StatusCode);
        await ChangeKeyRowAsync(key, "user_id = NULL");

        var repeat = await IdempotentRoutes.SendAsync(other.Client, call, key);

        Assert.Equal(HttpStatusCode.Created, repeat.StatusCode);
        Assert.Equal("true", Assert.Single(repeat.Headers.GetValues("Idempotent-Replay")));
        Assert.Equal(1, await call.Effect());
    }

    [Fact]
    public async Task An_expired_key_is_free_for_another_user()
    {
        var (call, key) = (await PaymentAsync("10.00"), Guid.NewGuid().ToString());
        using var other = await OtherMember.WithoutCostsAsync(_company);
        Assert.Equal(HttpStatusCode.Created, (await IdempotentRoutes.SendAsync(_company, call, key)).StatusCode);
        await ChangeKeyRowAsync(key, "created_at = created_at - interval '25 hours'");

        var run = await IdempotentRoutes.SendAsync(other.Client, call, key);

        Assert.Equal(HttpStatusCode.Created, run.StatusCode);
        Assert.False(run.Headers.Contains("Idempotent-Replay"));
        Assert.Equal(2, await call.Effect());
    }

    [Fact]
    public async Task A_claim_without_an_answer_is_in_progress_for_another_user_too()
    {
        var (call, key) = (await PaymentAsync("10.00"), Guid.NewGuid().ToString());
        using var other = await OtherMember.WithoutCostsAsync(_company);
        Assert.Equal(HttpStatusCode.Created, (await IdempotentRoutes.SendAsync(_company, call, key)).StatusCode);
        await ChangeKeyRowAsync(key, "status = NULL, body = NULL");

        var repeat = await IdempotentRoutes.SendAsync(other.Client, call, key);

        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        Assert.Contains("idempotency.in_progress", await repeat.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(1, await call.Effect());
    }

    [Fact]
    public void A_row_answers_its_own_user_and_a_row_without_one_answers_anyone()
    {
        var (user, another) = (Guid.NewGuid(), Guid.NewGuid());

        Assert.True(IdempotencyStore<PaymentsDbContext>.IsCallers(user, user));
        Assert.False(IdempotencyStore<PaymentsDbContext>.IsCallers(user, another));
        Assert.False(IdempotencyStore<PaymentsDbContext>.IsCallers(user, null));
        Assert.True(IdempotencyStore<PaymentsDbContext>.IsCallers(null, user));
        Assert.True(IdempotencyStore<PaymentsDbContext>.IsCallers(null, null));
    }

    private static async Task AssertKeyUsedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"answered {(int) response.StatusCode}: {body}");
        Assert.Contains("idempotency.key_used", body, StringComparison.Ordinal);
        Assert.DoesNotContain("unitCost", body, StringComparison.Ordinal);
        Assert.DoesNotContain("totalCost", body, StringComparison.Ordinal);
        Assert.False(response.Headers.Contains("Idempotent-Replay"));
    }

    /// <summary>A payment on a posted invoice that owes 73.80.</summary>
    private async Task<RouteCall> PaymentAsync(string amount)
    {
        var invoice = await _world.PostedInvoiceAsync();
        return new RouteCall(
            "/api/payments/payments",
            new { invoiceId = invoice, amount, method = "bank", paymentDate = IdempotentRoutes.Today },
            () => _world.CountAsync($"SELECT count(*) FROM payments.payments WHERE tenant_id = '{_world.Tenant}'"));
    }

    /// <summary>Changes the company's one row of a payment key, as the owner, past row-level security.</summary>
    private async Task ChangeKeyRowAsync(string key, string set)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(_company.Handler.OwnerConnectionString, Ct);
        Assert.Equal(
            1,
            await TestDatabase.ExecuteAsync(
                owner, $"UPDATE payments.idempotency_keys SET {set} WHERE tenant_id = '{_world.Tenant}' AND key = '{key}'", Ct));
    }
}
