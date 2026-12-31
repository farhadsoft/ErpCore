using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ErpCore.IntegrationTests.Auth;
using ErpCore.IntegrationTests.Sales;
using static ErpCore.IntegrationTests.Payments.MoneyMoveCalls;
using static ErpCore.IntegrationTests.Payments.RefundCompany;

namespace ErpCore.IntegrationTests.Payments;

/// <summary>Money moved between tills and the bank, and the owner's money: what is recorded, what is refused and what the tills hold after it.</summary>
public sealed class MoneyMoveTests(PostgresFixture postgres, RefundHost host) : IAsyncLifetime, IClassFixture<RefundHost>, IClassFixture<PostgresFixture>
{
    private const string BeforeStart = "payments.before_start_date";

    private const string TillInvalid = "payments.till_invalid";

    private static readonly string[] KeptByAnUndo =
        ["number", "fromMethod", "fromWarehouseId", "fromWarehouseName", "toMethod", "toWarehouseId", "toWarehouseName", "employeeId", "books"];

    private static readonly string[] OwnerColumns = ["number", "direction", "method", "amount", "books"];

    private static readonly string[] Figures = ["start", "sales", "returned", "expenses", "transfers", "ownerMoney", "now"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await host.EnsureStartedAsync(postgres);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task Every_kind_of_money_in_a_day_adds_up_per_till_and_to_the_cash_account()
    {
        await using var company = await OpenAsync(host, "move-day");
        var sales = company.Sales;
        await sales.MapExpensesAsync();
        await sales.MapOpeningsAsync();
        await sales.MapOwnerMoneyAsync();
        var (first, second) = (company.Shop, await sales.CreateWarehouseAsync("SHOPB"));
        await sales.StartedAsync(Today.AddDays(-20));
        await sales.OpenedAsync("100.00", shop: first, date: Today.AddDays(-20));
        await sales.OpenedAsync("50.00", shop: second, date: Today.AddDays(-10));

        await sales.TrackedAsync(async () =>
        {
            var invoice = await company.InvoiceAsync();
            await company.PaidAsync(invoice, "40.00", Today, "cash");
            await company.PaidAsync(invoice, "20.00", Today, "card");

            // A sale of the first shop, paid into the second one's till.
            await company.PaidAsync(invoice, "25.00", Today, "cash", second);
            await CreatedAsync(company.RefundAsync(await company.OwedInvoiceAsync(), "9.00", "cash", till: first));
            await sales.CreatedExpenseAsync(Text(Today), "12.30", shop: first);

            await CreatedAsync(sales.TransferAsync(Place.Till(first), Place.Till(second), "30.00"));
            await CreatedAsync(sales.TransferAsync(Place.Till(first), Place.Bank, "60.00"));
            await CreatedAsync(sales.TransferAsync(Place.Bank, Place.Till(second), "5.50"));
            await CreatedAsync(sales.OwnerAsync("in", "200.00", shop: first));
            await CreatedAsync(sales.OwnerAsync("out", "15.00", shop: second));
            await CreatedAsync(sales.OwnerAsync("in", "1000.00", "bank"));
        });
        var wrong = await sales.MovedAsync(Place.Till(second), Place.Bank, "7.00");
        await sales.MoveUndoneAsync(Transfers, wrong);

        var tills = await company.ReadAsync("/api/payments/tills");
        Assert.Equal(
            [(first, "228.70"), (second, "95.50")],
            tills.GetProperty("rows").EnumerateArray().Select(row => (row.GetProperty("warehouseId").GetGuid(), row.GetProperty("balance").GetString()!)));
        Assert.Equal(("324.20", "324.20"), (tills.GetProperty("total").GetString(), tills.GetProperty("bookBalance").GetString()));

        Assert.Equal(
            "start 100.00, sales 40.00, returned 9.00, expenses 12.30, transfers -90.00, ownerMoney 200.00, now 228.70, waiting 0",
            await DayAsync(company, $"?warehouseId={first}"));
        Assert.Equal(
            "start 50.00, sales 25.00, returned 0.00, expenses 0.00, transfers 35.50, ownerMoney -15.00, now 95.50, waiting 0",
            await DayAsync(company, $"?warehouseId={second}"));

        // Between the two tills nothing left the company's cash; to and from the bank it did.
        Assert.Equal(
            "start 150.00, sales 65.00, returned 9.00, expenses 12.30, transfers -54.50, ownerMoney 185.00, now 324.20, waiting 0",
            await DayAsync(company, ""));

        // None of it is a payment of a customer.
        Assert.Equal(["-9.00", "20.00", "25.00", "40.00"], (await company.RowsAsync($"?from={Text(Today)}"))
            .Select(row => row.GetProperty("amount").GetString()!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_transfer_and_its_undo_keep_number_places_and_person_and_are_listed_for_both_shops()
    {
        await using var company = await OpenAsync(host, "move-list");
        var sales = company.Sales;
        var second = await sales.CreateWarehouseAsync("SHOPB");
        var third = await sales.CreateWarehouseAsync("SHOPC");
        var made = await CreatedAsync(sales.TransferAsync(Place.Till(company.Shop), Place.Till(second), "12.50", comment: "  Change  "));
        Assert.Equal(
            ($"PK/{Today.Year}/0001", "12.50", "Change", "none"),
            (made.GetProperty("number").GetString(), made.GetProperty("amount").GetString(), made.GetProperty("comment").GetString(), made.GetProperty("books").GetString()));
        Assert.Equal(
            ("cash", company.Shop, "cash", second),
            (made.GetProperty("fromMethod").GetString(), made.GetProperty("fromWarehouseId").GetGuid(), made.GetProperty("toMethod").GetString(), made.GetProperty("toWarehouseId").GetGuid()));
        var id = made.GetProperty("id").GetGuid();

        // Between two tills there is no entry to wait for, so it is taken back at once.
        var undo = await CreatedAsync(sales.UndoMoveAsync(Transfers, id));
        foreach (var same in KeptByAnUndo)
        {
            Assert.Equal(made.GetProperty(same).ToString(), undo.GetProperty(same).ToString());
        }

        Assert.Equal(("-12.50", id), (undo.GetProperty("amount").GetString(), undo.GetProperty("reversesId").GetGuid()));
        await RefusedAsync(sales.UndoMoveAsync(Transfers, id), HttpStatusCode.Conflict, "payments.already_reversed");
        await RefusedAsync(sales.UndoMoveAsync(Transfers, undo.GetProperty("id").GetGuid()), HttpStatusCode.UnprocessableEntity, "payments.not_reversible");
        await RefusedAsync(sales.UndoMoveAsync(OwnerMoney, id), HttpStatusCode.NotFound, "payments.move_not_found");
        await RefusedAsync(sales.UndoExpenseAsync(id, Text(Today)), HttpStatusCode.NotFound, "payments.expense_not_found");

        foreach (var (query, rows) in new[] { ("", 2), ($"?warehouseId={company.Shop}", 2), ($"?warehouseId={second}", 2), ($"?warehouseId={third}", 0), ($"?to={Text(Today.AddDays(-1))}", 0) })
        {
            var listed = (await company.ReadAsync(Transfers + query)).GetProperty("rows").EnumerateArray().ToList();
            Assert.Equal(rows, listed.Count);
            Assert.All(listed.Where(row => row.GetProperty("id").GetGuid() == id), row => Assert.Equal(undo.GetProperty("id").GetGuid(), row.GetProperty("reversedById").GetGuid()));
        }

        Assert.Empty((await sales.ExpensesAsync()).GetProperty("rows").EnumerateArray());
    }

    [Fact]
    public async Task A_member_of_both_shops_takes_back_a_transfer_between_them()
    {
        await using var company = await OpenAsync(host, "move-both");
        var second = await company.Sales.CreateWarehouseAsync("SHOPB");
        var transfer = await company.Sales.MovedAsync(Place.Till(company.Shop), Place.Till(second), "20.00");
        var member = await LocationScopeSetup.MemberAsync(host.Harness, company.Sales.Client, "Sales");
        await LocationScopeSetup.GrantAsync(host.Harness, company.Sales.Client, member.Email, ["payments.out", "payments.reverse"], "Sales");
        await LocationScopeSetup.RestrictAsync(host.Harness, member.Email, company.Shop, second);

        var undo = await CreatedAsync(BffHarness.PostJsonAsync(
            member.Browser,
            $"{Transfers}/{transfer}/reverse",
            new { date = Text(Today), reason = "Typed twice" },
            new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") }));

        Assert.Equal(("-20.00", transfer), (undo.GetProperty("amount").GetString(), undo.GetProperty("reversesId").GetGuid()));
        Assert.Equal("0.00", (await company.ReadAsync("/api/payments/tills")).GetProperty("total").GetString());
    }

    [Fact]
    public async Task What_the_owner_put_in_and_took_out_is_listed_with_its_direction()
    {
        await using var company = await OpenAsync(host, "owner-list");
        var sales = company.Sales;
        await sales.MapOwnerMoneyAsync();
        var (putIn, takenOut) = (Today.AddDays(-1), Today.AddDays(-2));
        var put = await sales.OwnerMovedAsync("in", "300.00", "bank", date: Text(putIn));
        await sales.OwnerMovedAsync("out", "40.00", shop: company.Shop, date: Text(takenOut));
        await sales.MoveUndoneAsync(OwnerMoney, put);

        var rows = (await company.ReadAsync(OwnerMoney)).GetProperty("rows").EnumerateArray()
            .Select(row => string.Join(' ', OwnerColumns.Select(name => row.GetProperty(name).GetString())));

        // A number carries the year of its document's date, and every year counts from 1: around New Year the two are of different years.
        var takenOutNumber = takenOut.Year == putIn.Year ? 2 : 1;
        Assert.Equal(
            [$"SP/{putIn.Year}/0001 in bank -300.00 posted", $"SP/{putIn.Year}/0001 in bank 300.00 posted", $"SP/{takenOut.Year}/{takenOutNumber:0000} out cash 40.00 posted"],
            rows);
        Assert.Single((await company.ReadAsync($"{OwnerMoney}?warehouseId={company.Shop}")).GetProperty("rows").EnumerateArray());
        Assert.Empty((await company.ReadAsync(Transfers)).GetProperty("rows").EnumerateArray());
        Assert.Equal("-40.00", (await company.ReadAsync("/api/payments/tills")).GetProperty("total").GetString());
    }

    [Fact]
    public async Task What_is_not_a_move_is_refused_and_takes_no_number()
    {
        await using var company = await OpenAsync(host, "move-refused");
        var sales = company.Sales;
        var till = Place.Till(company.Shop);
        await BadAsync(sales.TransferAsync(till, till), "payments.transfer_same_place");
        await BadAsync(sales.TransferAsync(Place.Bank, Place.Bank), "payments.transfer_same_place");
        await BadAsync(sales.TransferAsync(till, new Place("card")), "payments.method_invalid");
        await BadAsync(sales.TransferAsync(new Place("card"), till), "payments.method_invalid");
        await BadAsync(sales.TransferAsync(new Place("bank", company.Shop), till), TillInvalid);
        await BadAsync(sales.TransferAsync(new Place("bank", NoShop: true), till), TillInvalid);
        await BadAsync(sales.TransferAsync(new Place("cash", company.Shop, NoShop: true), Place.Bank), TillInvalid);
        await BadAsync(sales.TransferAsync(till, new Place("bank", company.Shop)), TillInvalid);
        await BadAsync(sales.TransferAsync(till, Place.Till(Guid.CreateVersion7())), TillInvalid);
        await BadAsync(sales.TransferAsync(Place.Till(Guid.CreateVersion7()), Place.Bank), TillInvalid);
        await BadAsync(sales.TransferAsync(till, Place.Bank, "0"), "payments.amount_invalid");
        await BadAsync(sales.TransferAsync(till, Place.Bank, "ten"), "payments.amount_format");
        await BadAsync(sales.TransferAsync(till, Place.Bank, date: "26.12.2026"), "payments.date_invalid");
        await BadAsync(sales.TransferAsync(till, Place.Bank, date: Text(Today.AddDays(1))), "payments.date_future");
        await BadAsync(sales.TransferAsync(till, Place.Bank, comment: "a\nb"), "payments.comment_invalid");
        await BadAsync(sales.OwnerAsync("back"), "payments.direction_invalid");
        await BadAsync(sales.OwnerAsync("in", method: "card"), "payments.method_invalid");
        await BadAsync(sales.OwnerAsync("in", method: "bank", shop: company.Shop), TillInvalid);
        await BadAsync(sales.OwnerAsync("in", "-1.00"), "payments.amount_invalid");
        await BadAsync(sales.OwnerAsync("out", date: Text(Today.AddDays(1))), "payments.date_future");

        // With two shops a till has to be named.
        await sales.CreateWarehouseAsync("SHOPB");
        await BadAsync(sales.TransferAsync(Place.Bank, Place.Till()), "payments.till_required");
        await BadAsync(sales.TransferAsync(Place.Till(), Place.Bank), "payments.till_required");
        await BadAsync(sales.OwnerAsync("in"), "payments.till_required");

        Assert.Equal($"PK/{Today.Year}/0001", (await CreatedAsync(sales.TransferAsync(till, Place.Bank))).GetProperty("number").GetString());
        Assert.Equal($"SP/{Today.Year}/0001", (await CreatedAsync(sales.OwnerAsync("in", shop: company.Shop))).GetProperty("number").GetString());

        static Task BadAsync(Task<HttpResponseMessage> call, string code) => RefusedAsync(call, HttpStatusCode.BadRequest, code);
    }

    [Fact]
    public async Task Neither_side_of_a_move_is_dated_before_its_own_start()
    {
        await using var company = await OpenAsync(host, "move-start");
        var sales = company.Sales;
        var (early, late) = (Place.Till(company.Shop), Place.Till(await sales.CreateWarehouseAsync("SHOPB")));
        await sales.StartedAsync(Today.AddDays(-9));
        await sales.OpenedAsync("0.00", shop: early.Shop, date: Today.AddDays(-6));
        await sales.OpenedAsync("0.00", shop: late.Shop, date: Today.AddDays(-3));
        var between = Text(Today.AddDays(-4));

        await EarlyAsync(sales.TransferAsync(early, late, date: between));
        await EarlyAsync(sales.TransferAsync(late, early, date: between));
        await EarlyAsync(sales.TransferAsync(Place.Bank, late, date: between));
        await EarlyAsync(sales.OwnerAsync("in", shop: late.Shop, date: between));
        await EarlyAsync(sales.OwnerAsync("in", method: "bank", date: Text(Today.AddDays(-10))));
        await CreatedAsync(sales.TransferAsync(early, Place.Bank, date: between));
        await CreatedAsync(sales.TransferAsync(early, late, date: Text(Today.AddDays(-3))));

        static Task EarlyAsync(Task<HttpResponseMessage> call) => RefusedAsync(call, HttpStatusCode.BadRequest, BeforeStart);
    }

    [Theory]
    [InlineData("into the till")]
    [InlineData("out of the till")]
    [InlineData("the owner's")]
    public async Task A_till_does_not_start_after_money_that_already_moved_through_it(string move)
    {
        await using var company = await OpenAsync(host, "move-earlier");
        var sales = company.Sales;
        var till = Place.Till(await sales.CreateWarehouseAsync("SHOPB"));
        await sales.StartedAsync(Today.AddDays(-9));
        var day = Text(Today.AddDays(-5));
        await CreatedAsync(move switch
        {
            "into the till" => sales.TransferAsync(Place.Till(company.Shop), till, date: day),
            "out of the till" => sales.TransferAsync(till, Place.Till(company.Shop), date: day),
            _ => sales.OwnerAsync("in", shop: till.Shop, date: day),
        });

        await RefusedAsync(
            sales.OpeningAsync("1.00", shop: till.Shop, date: Today.AddDays(-4)), HttpStatusCode.Conflict, "payments.start_has_earlier_rows");
        await sales.OpenedAsync("0.00", shop: till.Shop, date: Today.AddDays(-5));
    }

    [Fact]
    public async Task A_closed_shops_till_is_only_emptied()
    {
        await using var company = await OpenAsync(host, "move-closed-shop");
        var sales = company.Sales;
        var closed = Place.Till(await sales.CreateWarehouseAsync("SHOPB"));
        var kept = await CreatedAsync(sales.TransferAsync(Place.Till(company.Shop), closed, "8.00"));
        await company.DeactivateAsync(closed.Shop!.Value, "SHOPB");

        await RefusedAsync(sales.TransferAsync(Place.Bank, closed), HttpStatusCode.BadRequest, TillInvalid);
        await RefusedAsync(sales.OwnerAsync("out", shop: closed.Shop), HttpStatusCode.BadRequest, TillInvalid);

        await CreatedAsync(sales.TransferAsync(closed, Place.Till(company.Shop), "8.00"));
        await CreatedAsync(sales.UndoMoveAsync(Transfers, kept.GetProperty("id").GetGuid()));
        var tills = await company.ReadAsync("/api/payments/tills");
        Assert.Equal("0.00", tills.GetProperty("total").GetString());
        Assert.Equal(
            ["8.00", "-8.00"], tills.GetProperty("rows").EnumerateArray().Select(row => row.GetProperty("balance").GetString()!));
    }

    [Fact]
    public async Task Cash_of_no_shop_is_moved_into_a_till()
    {
        await using var company = SalesHarness.OnHost(host.Harness, "move-no-shop");
        await company.InitializeAsync();
        await CreatedAsync(company.OwnerAsync("in", "30.00"));
        var shop = await company.CreateWarehouseAsync();

        var made = await CreatedAsync(company.TransferAsync(Place.Nowhere, Place.Till(shop), "30.00"));
        Assert.Equal(JsonValueKind.Null, made.GetProperty("fromWarehouseId").ValueKind);

        var tills = await company.Client.GetFromJsonAsync<JsonElement>("/api/payments/tills", Ct);
        Assert.Equal(
            [(shop.ToString(), "30.00")],
            tills.GetProperty("rows").EnumerateArray()
                .Where(row => row.GetProperty("balance").GetString() != "0.00")
                .Select(row => (row.GetProperty("warehouseId").ToString(), row.GetProperty("balance").GetString()!)));
    }

    [Fact]
    public async Task Two_undos_at_once_take_a_transfer_back_once()
    {
        await using var company = await OpenAsync(host, "move-race");
        var sales = company.Sales;
        var transfer = await sales.MovedAsync(Place.Till(company.Shop), Place.Bank, "10.00");

        var answers = await Task.WhenAll(sales.UndoMoveAsync(Transfers, transfer), sales.UndoMoveAsync(Transfers, transfer));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], answers.Select(answer => answer.StatusCode).Order());
        Assert.Equal("0.00", (await company.ReadAsync("/api/payments/tills")).GetProperty("total").GetString());
    }

    [Fact]
    public async Task A_seller_neither_moves_money_nor_sees_it()
    {
        await using var company = await OpenAsync(host, "move-seller");
        var transfer = (await CreatedAsync(company.Sales.TransferAsync(Place.Till(company.Shop), Place.Bank))).GetProperty("id").GetGuid();
        var (seller, _) = await company.MemberAsync("mover", "Sales");
        var body = TransferBody(Place.Till(company.Shop), Place.Bank, "1.00", Text(Today));
        var owner = new { date = Text(Today), direction = "out", method = "cash", amount = "1.00" };
        foreach (var (path, sent) in new (string, object)[]
        {
            (Transfers, body), ($"{Transfers}/{transfer}/reverse", new { date = Text(Today), reason = "x" }), (OwnerMoney, owner), ($"{OwnerMoney}/{transfer}/reverse", new { date = Text(Today), reason = "x" }),
        })
        {
            var key = new Dictionary<string, string> { ["Idempotency-Key"] = Guid.NewGuid().ToString("N") };
            Assert.Equal(HttpStatusCode.Forbidden, (await BffHarness.PostJsonAsync(seller, path, sent, key)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync(Transfers, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await seller.GetAsync(OwnerMoney, Ct)).StatusCode);
    }

    private static async Task<string> DayAsync(RefundCompany company, string query)
    {
        var day = await company.ReadAsync($"/api/payments/tills/today{query}");
        var figures = Figures.Select(name => $"{name} {day.GetProperty(name).GetString()}");
        return $"{string.Join(", ", figures)}, waiting {day.GetProperty("waiting").GetProperty("count").GetInt32().ToString(CultureInfo.InvariantCulture)}";
    }
}
