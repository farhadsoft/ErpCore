using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>
/// The company's expenses through the API: what is stored, what is refused, whose till pays, who is named on the row, who may see it, and
/// that none of it leaks into the payment list, its export or the day total.
/// </summary>
public sealed class ExpenseTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private static readonly string Day = Text(Today);

    private RefundCompany _company = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SalesHarness Sales => _company.Sales;

    public async ValueTask InitializeAsync()
    {
        await host.EnsureStartedAsync(postgres);
        _company = await OpenAsync(host, "expense");
        await Sales.MapExpensesAsync();
    }

    public async ValueTask DisposeAsync() => await _company.DisposeAsync();

    [Fact]
    public async Task Every_category_is_kept_with_its_number_shop_and_comment_and_the_list_adds_them_up()
    {
        var number = 0;
        foreach (var category in new[] { "rent", "salary", "transport", "utilities", "other" })
        {
            var row = await Sales.CreatedExpenseAsync(Day, "10.50", category, comment: "  Kirayə, dekabr  ");
            Assert.Equal($"XR/{Today.Year}/{++number:0000}", row.GetProperty("number").GetString());
            Assert.Equal(category, row.GetProperty("category").GetString());
            Assert.Equal("10.50", row.GetProperty("amount").GetString());
            Assert.Equal("PLN", row.GetProperty("currency").GetString());
            Assert.Equal(_company.Shop, Shop(row));
            Assert.Equal("Kirayə, dekabr", row.GetProperty("comment").GetString());
            Assert.Equal("pending", row.GetProperty("books").GetString());
        }

        await Sales.CreatedExpenseAsync(Day, "4.50", "rent", "bank");

        var list = await Sales.ExpensesAsync();
        Assert.Equal(6, list.GetProperty("rows").GetArrayLength());
        Assert.Equal("57.00", list.GetProperty("total").GetString());
        Assert.Equal("PLN", list.GetProperty("currency").GetString());
        Assert.Equal(
            ["rent=15.00", "salary=10.50", "transport=10.50", "utilities=10.50", "other=10.50"],
            list.GetProperty("totals").EnumerateArray().Select(total => $"{total.GetProperty("category").GetString()}={total.GetProperty("amount").GetString()}"));
    }

    [Fact]
    public async Task The_list_is_filtered_by_date_shop_category_and_method()
    {
        var second = await Sales.CreateWarehouseAsync("SECOND");
        var early = Id(await Sales.CreatedExpenseAsync(Text(Today.AddDays(-3)), shop: _company.Shop));
        var till = Id(await Sales.CreatedExpenseAsync(Day, category: "rent", shop: second));
        var bank = Id(await Sales.CreatedExpenseAsync(Day, category: "salary", method: "bank"));

        Assert.Equal([early], await IdsAsync($"?to={Text(Today.AddDays(-3))}"));
        Assert.Equal(Sorted(till, bank), await IdsAsync($"?from={Text(Today.AddDays(-2))}"));
        Assert.Equal([till], await IdsAsync($"?warehouseId={second}"));
        Assert.Equal([till], await IdsAsync("?category=rent"));
        Assert.Equal([bank], await IdsAsync("?method=bank"));
        Assert.Equal("10.00", (await Sales.ExpensesAsync("?method=bank")).GetProperty("total").GetString());
        await RefusedAsync(Sales.Client.GetAsync($"{ExpenseCalls.Path}?category=food", Ct), HttpStatusCode.BadRequest, "payments.category_invalid");
        await RefusedAsync(Sales.Client.GetAsync($"{ExpenseCalls.Path}?method=card", Ct), HttpStatusCode.BadRequest, "payments.method_invalid");
    }

    [Fact]
    public async Task A_wrong_field_is_refused_and_nothing_is_stored()
    {
        await RefusedAsync(Sales.ExpenseAsync("24.12.2026"), HttpStatusCode.BadRequest, "payments.date_invalid");
        await RefusedAsync(Sales.ExpenseAsync(Text(Today.AddDays(1))), HttpStatusCode.BadRequest, "payments.date_future");
        foreach (var (amount, code) in new[] { ("0", "invalid"), ("1.005", "format"), ("-1.00", "invalid"), ("10000000000000000.00", "invalid"), ("ten", "format") })
        {
            await RefusedAsync(Sales.ExpenseAsync(Day, amount), HttpStatusCode.BadRequest, $"payments.amount_{code}");
        }

        foreach (var category in new[] { null, "food", "Rent" })
        {
            await RefusedAsync(Sales.ExpenseAsync(Day, category: category), HttpStatusCode.BadRequest, "payments.category_invalid");
        }

        foreach (var method in new[] { null, "card" })
        {
            await RefusedAsync(Sales.ExpenseAsync(Day, method: method), HttpStatusCode.BadRequest, "payments.method_invalid");
        }

        foreach (var comment in new[] { "two\nlines", "two\u2028lines", "a\u202Eb", "a\u200Bb", new string('x', 501) })
        {
            await RefusedAsync(Sales.ExpenseAsync(Day, comment: comment), HttpStatusCode.BadRequest, "payments.comment_invalid");
        }

        Assert.Empty(await IdsAsync());

        // A refused expense takes no number: the first one kept is number one.
        Assert.EndsWith("/0001", (await Sales.CreatedExpenseAsync(Day)).GetProperty("number").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Both_writes_need_a_key_and_the_same_key_writes_one_row_and_one_entry()
    {
        var body = new { date = Day, category = "other", method = "cash", amount = "10.00" };
        Assert.Equal(HttpStatusCode.BadRequest, (await Sales.PostJsonAsync(ExpenseCalls.Path, body)).StatusCode);
        Assert.Empty(await IdsAsync());

        var ids = new HashSet<Guid>();
        await Sales.TrackedAsync(async () =>
        {
            for (var i = 0; i < 2; i++)
            {
                ids.Add(Id(await CreatedAsync(Sales.ExpenseAsync(Day, key: "expense-once"))));
            }
        });
        var expense = Assert.Single(ids);
        Assert.Equal([expense], await IdsAsync());
        Assert.Equal(1, await EntriesAsync("payments.expense"));

        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await Sales.PostJsonAsync($"{ExpenseCalls.Path}/{expense}/reverse", new { date = Day, reason = "Typed twice" })).StatusCode);
        Assert.Equal([expense], await IdsAsync());
    }

    [Fact]
    public async Task An_undo_is_a_second_row_with_the_same_number_and_the_opposite_amount()
    {
        var expense = await Sales.SpentAsync(Text(Today.AddDays(-2)), "25.00", "rent");
        var undo = await CreatedAsync(Sales.UndoExpenseAsync(expense, Day, "  Typed twice "));

        var rows = (await Sales.ExpensesAsync()).GetProperty("rows").EnumerateArray().ToDictionary(Id);
        Assert.Equal(2, rows.Count);
        var original = rows[expense];
        Assert.Equal(expense, undo.GetProperty("reversesId").GetGuid());
        Assert.Equal(Id(undo), original.GetProperty("reversedById").GetGuid());
        Assert.Equal(original.GetProperty("number").GetString(), undo.GetProperty("number").GetString());
        Assert.Equal("-25.00", undo.GetProperty("amount").GetString());
        Assert.Equal("rent", undo.GetProperty("category").GetString());
        Assert.Equal("Typed twice", undo.GetProperty("reason").GetString());
        Assert.Equal(Shop(original), Shop(undo));
        Assert.Equal("0.00", (await Sales.ExpensesAsync()).GetProperty("total").GetString());

        // The undo is dated outside this period, and its row is still marked.
        var alone = Assert.Single((await Sales.ExpensesAsync($"?to={Text(Today.AddDays(-1))}")).GetProperty("rows").EnumerateArray());
        Assert.Equal(Id(undo), alone.GetProperty("reversedById").GetGuid());
    }

    [Fact]
    public async Task An_undo_is_refused_when_repeated_undone_itself_misdated_unexplained_or_unknown()
    {
        var expense = await Sales.SpentAsync(Text(Today.AddDays(-2)));

        await RefusedAsync(Sales.UndoExpenseAsync(expense, Text(Today.AddDays(-3))), HttpStatusCode.Conflict, "payments.reverse_date_early");
        await RefusedAsync(Sales.UndoExpenseAsync(expense, Text(Today.AddDays(1))), HttpStatusCode.BadRequest, "payments.reverse_date_future");
        await RefusedAsync(Sales.UndoExpenseAsync(expense, Day, " "), HttpStatusCode.BadRequest, "payments.reason_invalid");
        await RefusedAsync(Sales.UndoExpenseAsync(Guid.CreateVersion7(), Day), HttpStatusCode.NotFound, "payments.expense_not_found");

        var undo = Id(await CreatedAsync(Sales.UndoExpenseAsync(expense, Day)));
        await RefusedAsync(Sales.UndoExpenseAsync(expense, Day), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(Sales.UndoExpenseAsync(undo, Day), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        Assert.Equal(Sorted(expense, undo), await IdsAsync());
    }

    [Fact]
    public async Task Of_undos_sent_at_the_same_moment_one_wins()
    {
        var expense = await Sales.SpentAsync(Day);

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Sales.UndoExpenseAsync(expense, Day)));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Created);
        Assert.Equal(4, answers.Count(answer => answer.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(2, (await IdsAsync()).Length);
    }

    [Fact]
    public async Task An_expense_the_ledger_has_not_posted_is_not_undone_and_the_list_says_so()
    {
        // A second Polish company, with no account chosen for the expense.
        await using var company = await OpenAsync(host, "expense-unmapped");
        await company.Sales.UnmapAsync("expense_other");
        var expense = await company.Sales.SpentAsync(Day);

        await RefusedAsync(company.Sales.UndoExpenseAsync(expense, Day), HttpStatusCode.Conflict, "payments.original_not_booked");
        var row = Assert.Single((await company.Sales.ExpensesAsync()).GetProperty("rows").EnumerateArray());
        Assert.Equal("failed", row.GetProperty("books").GetString());

        var posted = await Sales.SpentAsync(Day);
        var booked = Assert.Single((await Sales.ExpensesAsync()).GetProperty("rows").EnumerateArray());
        Assert.Equal((posted, "posted"), (Id(booked), booked.GetProperty("books").GetString()));
    }

    [Fact]
    public async Task Cash_leaves_the_till_that_is_named_the_only_one_or_none_where_there_is_no_shop()
    {
        Assert.Equal(_company.Shop, Shop(await Sales.CreatedExpenseAsync(Day)));

        var second = await Sales.CreateWarehouseAsync("SECOND");
        await RefusedAsync(Sales.ExpenseAsync(Day), HttpStatusCode.BadRequest, "payments.till_required");
        var named = await Sales.CreatedExpenseAsync(Day, shop: second);
        Assert.Equal((second, true), (Shop(named)!.Value, named.GetProperty("warehouseName").GetString()!.Length > 0));

        await _company.DeactivateAsync(second, "SECOND");
        await RefusedAsync(Sales.ExpenseAsync(Day, shop: second), HttpStatusCode.BadRequest, "payments.till_invalid");
        Assert.Equal(_company.Shop, Shop(await Sales.CreatedExpenseAsync(Day)));

        await using var stranger = await StrangerAsync();
        Assert.Null(Shop(await stranger.CreatedExpenseAsync(Day)));
        await RefusedAsync(stranger.ExpenseAsync(Day, shop: _company.Shop), HttpStatusCode.BadRequest, "payments.till_invalid");
    }

    [Fact]
    public async Task The_bank_has_no_shop()
    {
        await RefusedAsync(Sales.ExpenseAsync(Day, method: "bank", shop: _company.Shop), HttpStatusCode.BadRequest, "payments.till_invalid");
        Assert.Null(Shop(await Sales.CreatedExpenseAsync(Day, method: "bank")));
    }

    [Fact]
    public async Task A_payment_a_refund_and_an_expense_name_the_employee_the_request_names_or_the_users_own()
    {
        var aysel = await EmployeeAsync(Sales, "Aysel");
        var invoice = await _company.InvoiceAsync();
        var owed = await _company.OwedInvoiceAsync();

        foreach (var write in Writes(invoice, owed))
        {
            var named = await CreatedAsync(write(aysel));
            Assert.Equal((aysel, "Aysel"), Employee(named));
        }

        var own = new HashSet<(Guid, string)>();
        foreach (var write in Writes(invoice, owed))
        {
            own.Add(Employee(await CreatedAsync(write(null))));
        }

        var (employee, name) = Assert.Single(own);
        Assert.NotEqual(aysel, employee);
        Assert.False(string.IsNullOrWhiteSpace(name));

        // The stored rows say what the answers said, and a rename later leaves them alone.
        Assert.Equal(HttpStatusCode.OK, (await RenameAsync(aysel, "Aysel M.", isActive: true)).StatusCode);
        Assert.Equal(2, (await _company.RowsAsync()).Count(row => row.GetProperty("employeeName").GetString() == "Aysel"));
        Assert.Single((await Sales.ExpensesAsync()).GetProperty("rows").EnumerateArray(), row => row.GetProperty("employeeName").GetString() == "Aysel");
    }

    [Fact]
    public async Task An_unknown_a_foreign_and_an_inactive_employee_are_refused_on_every_write()
    {
        var gone = await EmployeeAsync(Sales, "Gone");
        Assert.Equal(HttpStatusCode.OK, (await RenameAsync(gone, "Gone", isActive: false)).StatusCode);
        await using var stranger = await StrangerAsync();
        var foreign = await EmployeeAsync(stranger, "Foreign");
        var invoice = await _company.InvoiceAsync();
        var owed = await _company.OwedInvoiceAsync();
        var before = (await _company.RowsAsync()).Count;

        foreach (var write in Writes(invoice, owed))
        {
            await RefusedAsync(write(Guid.CreateVersion7()), HttpStatusCode.BadRequest, "identity.employee_unknown");
            await RefusedAsync(write(foreign), HttpStatusCode.BadRequest, "identity.employee_unknown");
            await RefusedAsync(write(gone), HttpStatusCode.Conflict, "identity.employee_inactive");
        }

        Assert.Equal(before, (await _company.RowsAsync()).Count);
        Assert.Empty(await IdsAsync());
    }

    [Fact]
    public async Task A_seller_neither_sees_writes_nor_undoes_an_expense_and_an_accountant_does_all_three()
    {
        var expense = await Sales.SpentAsync(Day);
        var (seller, _) = await _company.MemberAsync("expense-seller", "Sales");
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync(ExpenseCalls.Path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ExpenseCalls.ExpenseAsync(seller, Day)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ExpenseCalls.UndoExpenseAsync(seller, expense, Day)).StatusCode);
        Assert.Equal([expense], await IdsAsync());

        var (accountant, _) = await _company.MemberAsync("expense-accountant", "Accountant");
        Assert.Equal(HttpStatusCode.OK, (await accountant.GetAsync(ExpenseCalls.Path, Ct)).StatusCode);
        await CreatedAsync(ExpenseCalls.ExpenseAsync(accountant, Day));
        await CreatedAsync(ExpenseCalls.UndoExpenseAsync(accountant, expense, Day));
    }

    [Fact]
    public async Task Another_company_neither_sees_nor_undoes_an_expense()
    {
        var expense = await Sales.SpentAsync(Day);
        await using var stranger = await StrangerAsync();

        Assert.Empty((await stranger.ExpensesAsync()).GetProperty("rows").EnumerateArray());
        await RefusedAsync(stranger.UndoExpenseAsync(expense, Day), HttpStatusCode.NotFound, "payments.expense_not_found");
        Assert.Equal([expense], await IdsAsync());
    }

    [Fact]
    public async Task An_expense_changes_neither_the_payment_list_nor_its_export_nor_the_day_total()
    {
        await _company.PaidAsync(await _company.InvoiceAsync(), "30.00", Today, "cash");
        var period = $"from={Text(Today.AddDays(-30))}&to={Day}";
        var list = await _company.ReadAsync("/api/payments/payments");
        var file = await _company.FileAsync(period);
        var day = await _company.ReadAsync($"/api/payments/day-totals?date={Day}");

        var expense = await Sales.SpentAsync(Day, "12.00");
        await CreatedAsync(Sales.UndoExpenseAsync(expense, Day));
        await Sales.CreatedExpenseAsync(Day, "7.00", method: "bank");

        Assert.Equal(list.GetRawText(), (await _company.ReadAsync("/api/payments/payments")).GetRawText());
        Assert.Equal(file, await _company.FileAsync(period));
        Assert.Equal(day.GetRawText(), (await _company.ReadAsync($"/api/payments/day-totals?date={Day}")).GetRawText());
    }

    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();

    private static Guid? Shop(JsonElement row) =>
        row.GetProperty("warehouseId") is { ValueKind: not JsonValueKind.Null } shop ? shop.GetGuid() : null;

    private static (Guid Id, string Name) Employee(JsonElement row) =>
        (row.GetProperty("employeeId").GetGuid(), row.GetProperty("employeeName").GetString()!);

    private static Guid[] Sorted(params Guid[] ids) => [.. ids.Order()];

    private static async Task<Guid> EmployeeAsync(SalesHarness company, string name) =>
        Id(await CreatedAsync(company.PostJsonAsync("/api/identity/employees", new { name })));

    private Task<HttpResponseMessage> RenameAsync(Guid employee, string name, bool isActive) =>
        Sales.PutJsonAsync($"/api/identity/employees/{employee}", new { name, isActive });

    /// <summary>One cent paid, given back and spent, each stamped with the employee it is given.</summary>
    private Func<Guid?, Task<HttpResponseMessage>>[] Writes(PostedInvoice invoice, PostedInvoice owed) =>
    [
        employee => Sales.PostJsonAsync(
            "/api/payments/payments", new { invoiceId = invoice.Id, amount = "0.01", method = "bank", paymentDate = Day, employeeId = employee }),
        employee => BffHarness.PostJsonAsync(
            Sales.Client,
            "/api/payments/refunds",
            new { invoiceId = owed.Id, amount = "0.01", method = "bank", refundDate = Day, employeeId = employee },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") }),
        employee => Sales.ExpenseAsync(Day, "0.01", employee: employee),
    ];

    /// <summary>A second company, without a warehouse.</summary>
    private async Task<SalesHarness> StrangerAsync()
    {
        var stranger = SalesHarness.OnHost(host.Harness, "expense-stranger");
        await stranger.InitializeAsync();
        return stranger;
    }

    private async Task<Guid[]> IdsAsync(string query = "") =>
        Sorted([.. (await Sales.ExpensesAsync(query)).GetProperty("rows").EnumerateArray().Select(Id)]);

    private async Task<long> EntriesAsync(string sourceType)
    {
        await using var owner = await TestDatabase.OpenOwnerConnectionAsync(postgres.MigrationsConnectionString, Ct);
        return await TestDatabase.CountAsync(
            owner,
            $"SELECT count(*) FROM ledger.journal_entries WHERE tenant_id = '{Sales.Tenant.Value}' AND source_type = '{sourceType}'",
            Ct);
    }
}
