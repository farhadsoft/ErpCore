using System.Data.Common;
using ErpCore.Infrastructure.Export;
using ErpCore.Modules.Catalog.Contracts;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Reporting.Application;
using ErpCore.Modules.Reporting.Infrastructure;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Reporting.Tests;

/// <summary>
/// The arithmetic of Sales by product and Income by product without a database: which price a line takes, where it is rounded, what a
/// missing price does, and that a page never changes a total. The cost right is checked here at the reads themselves.
/// </summary>
public sealed class ProductReportsTests
{
    private static readonly DateOnly From = new(2026, 10, 1);

    private static readonly DateOnly To = new(2026, 10, 31);

    private static readonly Guid Tea = Id(1);

    private static readonly Guid Coffee = Id(2);

    private static readonly Guid Delivery = Id(3);

    private static readonly PriceListInfo Shop = new(Id(101), "Satış", true, "AZN");

    private static readonly PriceListInfo Cost = new(Id(102), "Maya", false, "AZN");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Income_is_the_sales_less_the_booked_cost_and_a_credit_note_gives_its_cost_back()
    {
        var invoice = Id(11);
        var note = Id(12);
        var world = new World
        {
            Lines =
            [
                Sale(invoice, Tea, 3m, 30m),
                Return(note, Tea, 1m, 10m, new DateOnly(2026, 9, 1)),
                Sale(invoice, Delivery, 1m, 5m) with { ProductKind = ProductKinds.Service },
            ],
            Booked = [Booked(invoice, Tea, 10.01m), Booked(note, Tea, 3.34m)],
        };

        var view = await world.IncomeAsync(null);

        var tea = view.Rows.Single(row => row.Product.ProductId == Tea);
        Assert.Equal((20m, 6.67m, 13.33m), (tea.Product.Net, tea.Cost, tea.Income));
        var delivery = view.Rows.Single(row => row.Product.ProductId == Delivery);
        Assert.Null(delivery.Cost);
        Assert.Equal(5m, delivery.Income);
        Assert.False(delivery.NoPrice);
        Assert.Equal((25m, 6.67m, 18.33m, 0), (view.Totals.Net, view.Totals.Cost, view.Totals.Income, view.Totals.NoPriceProducts));
        Assert.Null(view.PriceListId);
    }

    [Fact]
    public async Task A_sale_takes_the_price_of_its_day_and_a_return_the_price_of_the_day_it_was_sold()
    {
        var world = new World
        {
            Lines =
            [
                Sale(Id(11), Tea, 1m, 10m, new DateOnly(2026, 10, 2)),
                Sale(Id(12), Tea, 1m, 10m, new DateOnly(2026, 10, 20)),
                Return(Id(13), Tea, 1m, 10m, new DateOnly(2026, 10, 2)) with { SaleDate = new DateOnly(2026, 10, 25) },
            ],
            Prices = { [Shop.Id] = [(Tea, new DateOnly(2026, 1, 1), 4m), (Tea, new DateOnly(2026, 10, 10), 7m)] },
        };

        var row = Assert.Single((await world.IncomeAsync(Shop.Id)).Rows);

        // 4 + 7 - 4: the first sale came back whole, so only the second is left.
        Assert.Equal((10m, 7m, 3m), (row.Product.Net, row.Cost, row.Income));
    }

    [Fact]
    public async Task Each_line_is_rounded_away_from_zero_before_it_is_added()
    {
        var world = new World
        {
            Lines = [Sale(Id(11), Tea, 1m, 2m), Sale(Id(12), Tea, 1m, 2m), Sale(Id(13), Tea, 3m, 6m)],
            Prices = { [Shop.Id] = [(Tea, From, 1.0050m)] },
        };

        var view = await world.IncomeAsync(Shop.Id);

        // 1.01 + 1.01 + 3.02 (3.015); one rounding of 5.025 would make 5.03, banker's rounding 5.02.
        Assert.Equal(5.04m, Assert.Single(view.Rows).Cost);
        Assert.Equal((5.04m, 4.96m), (view.Totals.Cost, view.Totals.Income));
    }

    [Fact]
    public async Task One_sale_without_a_price_leaves_the_whole_product_without_a_cost_and_is_counted_once()
    {
        var world = new World
        {
            Lines =
            [
                Sale(Id(11), Tea, 1m, 10m, new DateOnly(2026, 10, 2)),
                Sale(Id(12), Tea, 1m, 10m, new DateOnly(2026, 10, 3)),
                Sale(Id(13), Tea, 1m, 10m, new DateOnly(2026, 10, 20)),
                Sale(Id(13), Coffee, 2m, 8m, new DateOnly(2026, 10, 20)),
            ],
            Prices = { [Shop.Id] = [(Tea, new DateOnly(2026, 10, 10), 7m), (Coffee, From, 1.5m)] },
        };

        var view = await world.IncomeAsync(Shop.Id);

        var tea = view.Rows.Single(row => row.Product.ProductId == Tea);
        Assert.True(tea.NoPrice);
        Assert.Null(tea.Cost);
        Assert.Null(tea.Income);
        Assert.Equal((38m, 3m, 5m), (view.Totals.Net, view.Totals.Cost, view.Totals.Income));
        Assert.Equal((1, 30m), (view.Totals.NoPriceProducts, view.Totals.LeftOutNet));

        var file = ReportTables.ProductIncome(view);
        var written = file.Rows.Single(row => row[4].Number == 30m);
        Assert.Equal(["No price", "No price"], written.Skip(5).Select(cell => cell.Text));
        Assert.Equal([38m, 3m, 5m], file.Rows[^1].Skip(4).Select(cell => cell.Number));
        Assert.Equal([30m, null, null], file.Totals!.Skip(4).Select(cell => cell.Number));
        Assert.Equal(["Sales", $"Cost (at {view.PriceListName})", "Income"], file.Columns.Skip(4).Select(column => column.Header));

        // Nothing left out: the total is the last line, and at booked cost the column names no list.
        var booked = ReportTables.ProductIncome(await world.IncomeAsync(null));
        Assert.Equal("Total", booked.Totals![0].Text);
        Assert.Equal(2, booked.Rows.Count);
        Assert.Equal("Cost", booked.Columns[5].Header);
    }

    [Fact]
    public async Task A_credit_note_that_only_lowers_a_price_lowers_the_sales_and_needs_no_list_price()
    {
        var world = new World
        {
            // The sale is in another period, so nothing here moved goods.
            Lines = [Return(Id(11), Tea, 0m, 4m, new DateOnly(2026, 9, 1))],
        };

        var row = Assert.Single((await world.IncomeAsync(Shop.Id)).Rows);

        Assert.False(row.NoPrice);
        Assert.Equal((-4m, 0m, -4m), (row.Product.Net, row.Cost, row.Income));
    }

    [Fact]
    public async Task The_cost_list_by_its_id_is_read_through_the_cost_read_and_an_unknown_list_is_not_found()
    {
        var world = new World { Lines = [Sale(Id(11), Tea, 2m, 10m)], CostPrices = [(Tea, From, 3m)] };

        var view = await world.IncomeAsync(Cost.Id);
        Assert.Equal(("Maya", 6m), (view.PriceListName, Assert.Single(view.Rows).Cost));

        var unknown = await world.Reports().IncomeAsync(Query(), Id(999), Ct);
        Assert.Equal(ProductReports.PriceListNotFound, unknown.Error);
    }

    [Fact]
    public async Task Another_currency_is_refused_in_a_line_and_in_the_list()
    {
        var foreignLine = new World { Lines = [Sale(Id(11), Tea, 1m, 10m) with { Currency = "EUR" }] };
        Assert.Equal(ReportService.MixedCurrency, (await foreignLine.Reports().SalesAsync(Query(), Ct)).Error);
        Assert.Equal(ReportService.MixedCurrency, (await foreignLine.Reports().IncomeAsync(Query(), null, Ct)).Error);

        var foreignList = new World { Lines = [Sale(Id(11), Tea, 1m, 10m)], Lists = [Shop with { Currency = "EUR" }] };
        Assert.Equal(ReportService.MixedCurrency, (await foreignList.Reports().IncomeAsync(Query(), Shop.Id, Ct)).Error);
    }

    [Fact]
    public async Task Pages_follow_the_azerbaijani_alphabet_give_every_line_once_and_keep_the_totals_of_the_whole()
    {
        // Ç after C, Ə after E, Ş after S, "10" before "9"; three products share one name across the page boundaries.
        string[] order = ["10", "9", "Cib", "Çay", "Et", "Eyni", "Eyni", "Eyni", "Ələk", "Süd", "Şam", "Zirə"];
        var world = new World
        {
            // Ids run against the names, so an order or a cursor by id alone is seen.
            Names = order.Select((name, index) => (Id: Id(900 - index), Name: name)).ToDictionary(row => row.Id, row => row.Name),
        };
        world.Lines = [.. world.Names.Keys.Select((id, index) => Sale(Id(11), id, 1m, 10m + index))];
        var whole = await world.SalesAsync(Query());
        Assert.Equal(order, whole.Rows.Select(row => row.Name));

        foreach (var search in new[] { null, "e" })
        {
            var expected = await world.SalesAsync(Query(search));
            Assert.Null(expected.NextCursor);
            foreach (var limit in Enumerable.Range(1, 5))
            {
                var seen = new List<Guid>();
                ProductPosition? after = null;
                do
                {
                    var page = await world.SalesAsync(Query(search) with { Limit = limit, After = after });
                    Assert.Equal((expected.Totals, expected.RowCount), (page.Totals, page.RowCount));
                    seen.AddRange(page.Rows.Select(row => row.ProductId));
                    Assert.True(seen.Count <= expected.RowCount, "a line came twice");
                    after = ProductPosition.FromCursor(page.NextCursor).Value;
                }
                while (after is not null);

                Assert.Equal(expected.Rows.Select(row => row.ProductId), seen);
            }
        }
    }

    [Fact]
    public async Task Income_pages_keep_the_count_and_the_sales_of_every_product_without_a_price()
    {
        // The one with a price is on the last page.
        var ids = Enumerable.Range(200, 7).Select(Id).ToList();
        var world = new World { Lines = [.. ids.Select(id => Sale(Id(11), id, 1m, 10m))], Prices = { [Shop.Id] = [(ids[^1], From, 4m)] } };

        var view = (await world.Reports().IncomeAsync(Query() with { Limit = 2 }, Shop.Id, Ct)).Value;

        Assert.Equal(2, view.Rows.Count);
        Assert.NotNull(view.NextCursor);
        Assert.Equal((7, 70m, 4m, 6m, 6, 60m), (view.RowCount, view.Totals.Net, view.Totals.Cost, view.Totals.Income, view.Totals.NoPriceProducts, view.Totals.LeftOutNet));
    }

    [Theory]
    [InlineData("not a cursor")]
    [InlineData("AAAA")]
    [InlineData("====")]
    public void A_cursor_this_report_did_not_give_is_refused(string cursor) =>
        Assert.Equal(ProductPosition.CursorInvalid, ProductPosition.FromCursor(cursor).Error);

    [Fact]
    public async Task A_search_takes_a_part_of_the_name_or_code_or_a_whole_barcode()
    {
        var world = new World
        {
            Lines = [Sale(Id(11), Tea, 1m, 10m), Sale(Id(11), Coffee, 2m, 20m) with { UnitCode = "KGM" }],
            Names = new Dictionary<Guid, string> { [Tea] = "İri çay", [Coffee] = "Qəhvə" },
            Barcode = ("4006381333931", Coffee),
        };

        async Task<IEnumerable<Guid>> Found(string text) => (await world.SalesAsync(Query(text))).Rows.Select(row => row.ProductId);

        Assert.Equal([Tea], await Found("ÇAY"));
        Assert.Equal([Coffee], await Found("c-2"));
        Assert.Equal([Coffee], await Found("4006381333931"));
        Assert.Empty(await Found("400638133393"));

        // The totals are of what was found; two units together make no quantity.
        var all = await world.SalesAsync(Query());
        Assert.Null(all.Totals.Quantity);
        Assert.Null(all.Totals.Unit);
        var one = await world.SalesAsync(Query("qəh"));
        Assert.Equal((2m, "KGM", 20m), (one.Totals.Quantity, one.Totals.Unit, one.Totals.Net));
    }

    [Fact]
    public async Task A_company_without_vat_has_no_vat_columns_until_the_report_holds_vat()
    {
        var plain = new World { Payer = false, Lines = [Sale(Id(11), Tea, 1m, 10m) with { Vat = 0m, Gross = 10m }] };
        var view = await plain.SalesAsync(Query());
        Assert.False(view.ShowVat);
        var file = ReportTables.ProductSales(view);
        Assert.Equal(["Product", "Code", "Unit", "Quantity", "Amount"], file.Columns.Select(column => column.Header));
        Assert.All(file.Rows.Append(file.Totals!), row => Assert.Equal(5, row.Count));

        var stopped = new World { Payer = false, Lines = [Sale(Id(11), Tea, 1m, 10m)] };
        Assert.True((await stopped.SalesAsync(Query())).ShowVat);
        var payer = new World { Payer = true, Lines = [] };
        var columns = ReportTables.ProductSales(await payer.SalesAsync(Query())).Columns;
        Assert.Equal(["Product", "Code", "Unit", "Quantity", "Net", "VAT", "Gross"], columns.Select(column => column.Header));
    }

    [Fact]
    public async Task The_ledger_is_asked_only_for_the_first_page_of_the_whole_company()
    {
        var world = new World { Lines = [Sale(Id(11), Tea, 1m, 10m)] };
        var asked = Query() with { WithLedgerCheck = true };

        Assert.NotNull((await world.SalesAsync(asked)).LedgerCheck);
        Assert.Null((await world.SalesAsync(asked with { WarehouseId = Id(77) })).LedgerCheck);
        Assert.Null((await world.SalesAsync(asked with { Search = "x" })).LedgerCheck);
        Assert.Null((await world.SalesAsync(asked with { After = new ProductPosition("A", Tea) })).LedgerCheck);
    }

    [Fact]
    public async Task A_zero_value_invoice_is_not_a_pending_sale_in_the_income_report()
    {
        var world = new World { Lines = [Sale(Id(11), Tea, 1m, 0m)] };

        var income = await world.Reports().IncomeAsync(Query() with { WithLedgerCheck = true }, null, Ct);

        Assert.True(income.IsSuccess, income.Error?.Message);
        Assert.NotNull(income.Value.LedgerCheck);
        Assert.Equal(0, income.Value.LedgerCheck.PendingPostings);
    }

    [Fact]
    public async Task Without_the_cost_right_no_cost_read_is_made_and_income_is_refused_even_for_an_unknown_list()
    {
        var world = new World { MayReadCosts = false, Lines = [Sale(Id(11), Tea, 1m, 10m)] };
        var reads = world.Costs();

        Assert.Equal(CostReads.Denied, (await reads.BookedAsync([Id(11)], [], Ct)).Error);
        Assert.Equal(CostReads.Denied, (await reads.CostListAsync(Ct)).Error);
        Assert.Equal(CostReads.Denied, (await reads.CostListPricesAsync([new ProductOnDate(Tea, From)], Ct)).Error);
        foreach (var list in new Guid?[] { null, Shop.Id, Cost.Id, Id(999) })
        {
            Assert.Equal(CostReads.Denied, (await world.Reports().IncomeAsync(Query(), list, Ct)).Error);
        }

        Assert.Equal(0, world.CostReadCalls);
    }

    private static Guid Id(int number) => new(number, 0, 0, new byte[8]);

    private static ProductReportQuery Query(string? search = null) =>
        new(From, To, null, search, ReportingLimits.ExportRows, null, WithLedgerCheck: false);

    private static PostedLineInfo Sale(Guid document, Guid product, decimal quantity, decimal net, DateOnly? saleDate = null) =>
        new(document, SalesDocumentKinds.Invoice, Id(500), saleDate ?? From, product, "Snapshot", quantity, "18", net, net * 0.18m,
            net * 1.18m, "AZN", "C62", Id(77), saleDate ?? From, null, ProductKinds.Goods);

    private static PostedLineInfo Return(Guid document, Guid product, decimal quantity, decimal net, DateOnly soldOn) =>
        Sale(document, product, quantity, net) with { Kind = SalesDocumentKinds.CreditNote, OriginalSaleDate = soldOn };

    private static SalesDocumentCost Booked(Guid document, Guid product, decimal cost) =>
        new(document, product, new Money(cost, new Currency("AZN")));

    /// <summary>One company as the contracts would show it; a test fills in what it is about.</summary>
    private sealed class World :
        ISalesInvoiceQuery, IVatStatusQuery, IProductQuery, IPriceListQuery, ICostPriceListQuery, ISalesCostQuery, ICostAccess,
        ILedgerBalanceQuery, ITenantProfileQuery
    {
        public IReadOnlyList<PostedLineInfo> Lines { get; set; } = [];

        public IReadOnlyList<SalesDocumentCost> Booked { get; init; } = [];

        public Dictionary<Guid, (Guid Product, DateOnly From, decimal Price)[]> Prices { get; } = [];

        public (Guid Product, DateOnly From, decimal Price)[] CostPrices { get; init; } = [];

        public PriceListInfo[] Lists { get; init; } = [Shop];

        public Dictionary<Guid, string> Names { get; init; } = [];

        public (string Code, Guid Product) Barcode { get; init; }

        public bool Payer { get; init; } = true;

        public bool MayReadCosts { get; init; } = true;

        public int CostReadCalls { get; private set; }

        public CostReads Costs() => new(this, this, this);

        public ProductReports Reports() => new(this, this, this, this, Costs(), this, this);

        public async Task<ProductSalesView> SalesAsync(ProductReportQuery query)
        {
            var result = await Reports().SalesAsync(query, Ct);
            Assert.True(result.IsSuccess, result.Error?.Message);
            return result.Value;
        }

        public async Task<ProductIncomeView> IncomeAsync(Guid? list)
        {
            var result = await Reports().IncomeAsync(Query(), list, Ct);
            Assert.True(result.IsSuccess, result.Error?.Message);
            return result.Value;
        }

        public Task<IReadOnlyList<PostedLineInfo>> PostedLinesAsync(
            DateOnly? from, DateOnly? until, IReadOnlyCollection<Guid>? warehouseIds, CancellationToken cancellationToken) =>
            Task.FromResult(Lines);

        public Task<IReadOnlyList<PostedTotalInfo>> PostedTotalsAsync(PostedTotalsQuery query, CancellationToken cancellationToken) =>
            Task.FromResult(LineSums.Totals(Lines, query));

        public Task<IReadOnlyList<PostedNetInfo>> PostedNetsAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken) =>
            Task.FromResult(LineSums.Nets(Lines));

        public Task<IReadOnlyList<MonthlyNet>> NetByMonthAsync(DateOnly from, DateOnly until, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<InvoiceDebtInfo> DebtsAsync(DateOnly until, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> IsPayerOnAsync(DateOnly onDate, CancellationToken cancellationToken) => Task.FromResult(Payer);

        public Task<DateOnly?> LastNonPayerDayAsync(DateOnly onDate, CancellationToken cancellationToken) =>
            Task.FromResult<DateOnly?>(Payer ? null : onDate);

        public Task<bool> CanReadAsync(CancellationToken cancellationToken) => Task.FromResult(MayReadCosts);

        public Task<IReadOnlyList<SalesDocumentCost>> CostsAsync(
            IReadOnlyCollection<Guid> invoiceIds, IReadOnlyCollection<Guid> creditNoteIds, CancellationToken cancellationToken)
        {
            CostReadCalls++;
            return Task.FromResult<IReadOnlyList<SalesDocumentCost>>(
                [.. Booked.Where(row => invoiceIds.Contains(row.DocumentId) || creditNoteIds.Contains(row.DocumentId))]);
        }

        Task<PriceListInfo?> ICostPriceListQuery.FindAsync(CancellationToken cancellationToken)
        {
            CostReadCalls++;
            return Task.FromResult<PriceListInfo?>(Cost);
        }

        public Task<IReadOnlyDictionary<ProductOnDate, PriceListPrice>> PricesAsync(
            IReadOnlyCollection<ProductOnDate> wanted, CancellationToken cancellationToken)
        {
            CostReadCalls++;
            return Task.FromResult<IReadOnlyDictionary<ProductOnDate, PriceListPrice>>(Held(CostPrices, wanted));
        }

        public Task<PriceListInfo?> FindAsync(Guid id, CancellationToken cancellationToken) =>
            Task.FromResult(Lists.SingleOrDefault(list => list.Id == id));

        public Task<IReadOnlyDictionary<ProductOnDate, PriceListPrice>> PricesAsync(
            Guid priceListId, IReadOnlyCollection<ProductOnDate> wanted, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<ProductOnDate, PriceListPrice>>(Held(Prices.GetValueOrDefault(priceListId, []), wanted));

        private static Dictionary<ProductOnDate, PriceListPrice> Held(
            (Guid Product, DateOnly From, decimal Price)[] prices, IReadOnlyCollection<ProductOnDate> wanted) =>
            wanted
                .Select(pair => (pair, price: prices.Where(row => row.Product == pair.ProductId && row.From <= pair.Date).OrderBy(row => row.From).LastOrDefault()))
                .Where(row => row.price != default)
                .ToDictionary(row => row.pair, row => new PriceListPrice(row.price.Price, row.price.From));

        public Task<IReadOnlyDictionary<Guid, ProductLabel>> GetLabelsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<Guid, ProductLabel>>(ids.ToDictionary(
                id => id, id => new ProductLabel(Names.GetValueOrDefault(id, "Widget"), $"C-{Convert.ToInt32(id.ToString("N")[..8], 16)}", "C62")));

        public Task<Guid?> FindByBarcodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(code == Barcode.Code ? Barcode.Product : (Guid?)null);

        public Task<LedgerTurnover> TurnoverAsync(string role, DateOnly? from, DateOnly? until, CancellationToken cancellationToken) =>
            Task.FromResult(new LedgerTurnover(0m, 0m, "AZN"));

        public Task<IReadOnlySet<Guid>> PostedSourceIdsAsync(string sourceType, DateOnly? from, DateOnly? until, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());

        public Task<IReadOnlySet<Guid>> PostedAmongAsync(
            IReadOnlyCollection<string> sourceTypes, IReadOnlyCollection<Guid> sourceIds, DateOnly? until, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public DateTimeOffset? PostedBefore() => null;

        public Task<IReadOnlySet<Guid>> FailedSourceIdsAsync(string sourceType, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());

        public Task<TenantProfile?> GetCurrentAsync(CancellationToken cancellationToken) =>
            Task.FromResult<TenantProfile?>(new TenantProfile(
                new TenantId(Id(1)), "AZ", new Currency("AZN"), "Acme", null, null, null, null, null, null, null, null, null, true, "Asia/Baku"));

        public Task<int> UnresolvedFailureCountAsync(CancellationToken cancellationToken) => Task.FromResult(0);

        public Task<IReadOnlySet<Guid>> ReversedSourceIdsAsync(
            string sourceType, IReadOnlyCollection<Guid> sourceIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());

        public Task<InvoiceBalanceInfo?> GetAsync(Guid invoiceId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<PostedDocumentInfo>> PostedAsync(DateOnly? from, DateOnly? until, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        Task<IReadOnlyList<InvoiceBalanceInfo>> ISalesInvoiceQuery.GetManyAsync(IReadOnlyCollection<Guid> invoiceIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<CustomerInvoiceInfo>> OfCustomerAsync(Guid customerId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlySet<Guid>> InWarehousesAsync(
            IReadOnlyCollection<Guid> invoiceIds, IReadOnlyCollection<Guid> warehouseIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<PriceListInfo>> ListAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, PriceListPrice>> PricesAsync(
            Guid priceListId, IReadOnlyCollection<Guid> productIds, DateOnly onDate, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlySet<Guid>> PinAsync(
            IReadOnlyCollection<Guid> priceDocumentIds, DbTransaction transaction, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        Task<ProductInfo?> IProductQuery.GetAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, ProductInfo>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, ProductInfo>> GetByCodesAsync(IReadOnlyCollection<string> codes, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, string>> GetKindsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, string>> GetUnitCodesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ProductSearchHit>> SearchAsync(string text, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<GoodsPage> GoodsAsync(int skip, int take, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
