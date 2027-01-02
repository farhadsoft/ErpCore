using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Ledger.Application;

/// <summary>
/// The company's chart as the posting rules resolve it: a role to an account code, with the optional <c>role.rate</c> override of the
/// template. A role that is not mapped is <c>ledger.role_unmapped</c>; a code that is not an active account is
/// <c>ledger.account_unknown</c>. Both are the accountant's to fix, so both are expected failures, never exceptions.
/// </summary>
internal sealed class Chart(IReadOnlyDictionary<string, string> roles, IReadOnlySet<string> activeAccounts, string language = "en")
{
    /// <summary>The language of the company's book: the one its chart is named in, and the one new entry texts are written in.</summary>
    public string Language { get; } = language;

    public Result<AccountCode> Resolve(string role, string? rateCode = null)
    {
        if (rateCode is not null && roles.TryGetValue($"{role}.{rateCode}", out var specific))
        {
            return Accept(specific);
        }

        return roles.TryGetValue(role, out var code)
            ? Accept(code)
            : Result.Failure<AccountCode>(new Error(
                "ledger.role_unmapped",
                $"The chart of accounts maps no account to the role '{role}'. Set it on /api/ledger/roles."));
    }

    private Result<AccountCode> Accept(string code) =>
        activeAccounts.Contains(code)
            ? Result.Success(new AccountCode(code))
            : Result.Failure<AccountCode>(AccountRefusals.Unknown(
                code,
                $"The role maps to account '{code}', which is not an active account of this company."));
}

/// <summary>What the ledger is about to post: the lines, the date and the document they came from.</summary>
internal sealed record JournalPosting(
    DateOnly Date,
    string Description,
    string SourceType,
    Guid SourceEventId,
    IReadOnlyList<JournalLine> Lines)
{
    public bool IsEmpty => Lines.Count == 0;
}

/// <summary>
/// The posting rules, pure: an event and a chart in, the lines out. Nothing here reads the database or rounds money — the amounts
/// arrive as the document published them — so the same event always produces the same entry.
/// </summary>
internal static class PostingRules
{
    // The journal's source types are part of the Ledger's public reconciliation vocabulary (LedgerSourceTypes); these names point at
    // that one definition so a report cannot look for a spelling the journal never writes.
    public const string SalesInvoice = LedgerSourceTypes.SalesInvoice;

    public const string SalesCreditNote = LedgerSourceTypes.SalesCreditNote;

    public const string InventoryMovement = LedgerSourceTypes.InventoryMovement;

    public const string InventoryOpening = LedgerSourceTypes.InventoryOpening;

    public const string Payment = LedgerSourceTypes.Payment;

    public const string Refund = LedgerSourceTypes.Refund;

    public const string Expense = LedgerSourceTypes.Expense;

    public const string Opening = LedgerSourceTypes.Opening;

    public const string Transfer = LedgerSourceTypes.Transfer;

    public const string OwnerMoney = LedgerSourceTypes.OwnerMoney;

    public const string SupplierPayment = LedgerSourceTypes.SupplierPayment;

    public const string OpeningPayable = LedgerSourceTypes.OpeningPayable;

    // The reversals have no rule below: each mirrors the lines stored for its original, whatever the chart maps today.
    public const string PaymentReversal = LedgerSourceTypes.PaymentReversal;

    public const string RefundReversal = LedgerSourceTypes.RefundReversal;

    public const string ExpenseReversal = LedgerSourceTypes.ExpenseReversal;

    public const string OpeningReversal = LedgerSourceTypes.OpeningReversal;

    public const string TransferReversal = LedgerSourceTypes.TransferReversal;

    public const string OwnerMoneyReversal = LedgerSourceTypes.OwnerMoneyReversal;

    public const string SupplierPaymentReversal = LedgerSourceTypes.SupplierPaymentReversal;

    public const string OpeningPayableReversal = LedgerSourceTypes.OpeningPayableReversal;

    /// <summary>The role an expense is booked to: transport has an account of its own, every other category shares one.</summary>
    public static string ExpenseRole(string category) =>
        category == ExpenseCategories.Transport ? "expense_transport" : "expense_other";

    public const string Advance = LedgerSourceTypes.Advance;

    public const string AdvanceRefund = LedgerSourceTypes.AdvanceRefund;

    public const string AdvanceApplication = LedgerSourceTypes.AdvanceApplication;

    // Mirrored like the reversals above, so these two have no rule either.
    public const string AdvanceReversal = LedgerSourceTypes.AdvanceReversal;

    public const string AdvanceUnapply = LedgerSourceTypes.AdvanceUnapply;

    public const string OpeningReceivable = LedgerSourceTypes.OpeningReceivable;

    // Mirrored like the reversals above, so it has no rule either.
    public const string OpeningReceivableReversal = LedgerSourceTypes.OpeningReceivableReversal;

    public const string OpeningAdvance = LedgerSourceTypes.OpeningAdvance;

    // Mirrored like the reversals above, so it has no rule either.
    public const string OpeningAdvanceReversal = LedgerSourceTypes.OpeningAdvanceReversal;

    /// <summary>The role of what the company owes customers who paid before their invoice.</summary>
    public const string CustomerAdvances = "customer_advances";

    /// <summary>The role of the account every opening figure is booked against.</summary>
    public const string OpeningBalance = "opening_balance";

    /// <summary>The role of the account that holds what the owner put in and took out.</summary>
    public const string OwnerMoneyRole = "owner_money";

    public const string Receivables = "receivables";

    /// <summary>The role of what the company owes suppliers for goods it received.</summary>
    public const string SupplierDebts = "grni";

    public static bool IsOpening(string movementKind) =>
        movementKind is StockMovementKinds.Opening or StockMovementKinds.OpeningCancel;

    /// <summary>The source type a stock movement's entry is stored under; the posting and its retry must agree on it.</summary>
    public static string SourceTypeOf(string movementKind) => IsOpening(movementKind) ? InventoryOpening : InventoryMovement;

    public static Result<JournalPosting> For(SalesInvoicePosted posted, Chart chart, Currency baseCurrency)
    {
        if (posted.Net.Currency != baseCurrency)
        {
            return Mismatch(posted.Net.Currency, baseCurrency);
        }

        return Build(
            posted.IssueDate,
            SalesInvoice,
            posted.InvoiceId,
            PostingTexts.SalesInvoice(chart.Language, posted.Number),
            posted.Net.Currency,
            lines =>
            {
                var receivables = chart.Resolve("receivables");
                if (receivables.IsFailure)
                {
                    return Refuse(receivables);
                }

                Receivable(lines, posted.Gross, debit: true, receivables.Value);
                foreach (var posting in posted.Lines)
                {
                    if (RevenueOf(lines, posting, credit: true, chart) is { IsFailure: true } revenue)
                    {
                        return revenue;
                    }

                    if (OutputVatOf(lines, posting, credit: true, chart) is { IsFailure: true } vat)
                    {
                        return vat;
                    }
                }

                return CostOfGoods(lines, posted.CostOfGoods, chart);
            });
    }

    /// <summary>The credit note is the invoice's entry with the sides swapped, which is what makes it a correction and not a new sale.</summary>
    public static Result<JournalPosting> For(SalesCreditNotePosted posted, Chart chart, Currency baseCurrency)
    {
        if (posted.Net.Currency != baseCurrency)
        {
            return Mismatch(posted.Net.Currency, baseCurrency);
        }

        return Build(
            posted.IssueDate,
            SalesCreditNote,
            posted.CreditNoteId,
            PostingTexts.SalesCreditNote(chart.Language, posted.Number),
            posted.Net.Currency,
            lines =>
            {
                var receivables = chart.Resolve("receivables");
                if (receivables.IsFailure)
                {
                    return Refuse(receivables);
                }

                Receivable(lines, posted.Gross, debit: false, receivables.Value);
                foreach (var posting in posted.Lines)
                {
                    if (RevenueOf(lines, posting, credit: false, chart) is { IsFailure: true } revenue)
                    {
                        return revenue;
                    }

                    if (OutputVatOf(lines, posting, credit: false, chart) is { IsFailure: true } vat)
                    {
                        return vat;
                    }
                }

                // The cost the note releases goes the same way as the invoice's, mirrored: back into stock, out of COGS.
                return CostOfGoods(lines, posted.CostOfGoods, chart, mirror: true);
            });
    }

    /// <summary>A recorded payment: the money arrived, so the receivable it settles goes down (a credit note is not this).</summary>
    public static Result<JournalPosting> For(PaymentRecorded posted, Chart chart, Currency baseCurrency, string? invoiceNumber = null) =>
        Settlement(
            Payment,
            posted.PaymentId,
            PostingTexts.Payment(chart.Language, posted.Method, invoiceNumber),
            posted.PaymentDate,
            posted.Method,
            posted.Amount,
            chart,
            baseCurrency,
            Receivables,
            moneyIn: true);

    /// <summary>
    /// Money given back: the payment's entry with the sides swapped. It carries no VAT line, because the VAT moved with the credit note.
    /// </summary>
    public static Result<JournalPosting> For(PaymentRefunded posted, Chart chart, Currency baseCurrency, string? invoiceNumber = null) =>
        Settlement(
            Refund,
            posted.RefundId,
            PostingTexts.Refund(chart.Language, posted.Method, invoiceNumber),
            posted.RefundDate,
            posted.Method,
            posted.Amount,
            chart,
            baseCurrency,
            Receivables,
            moneyIn: false);

    /// <summary>
    /// Money spent: the category's expense account against cash or bank, for the whole amount. A company registered for VAT books it gross
    /// too, because input VAT is not kept apart.
    /// </summary>
    public static Result<JournalPosting> For(ExpenseRecorded posted, Chart chart, Currency baseCurrency)
    {
        if (posted.Amount.Currency != baseCurrency)
        {
            return Mismatch(posted.Amount.Currency, baseCurrency);
        }

        var description = PostingTexts.Expense(chart.Language, posted.Number, posted.Category);
        return Build(posted.ExpenseDate, Expense, posted.ExpenseId, description, posted.Amount.Currency, lines =>
        {
            var expense = chart.Resolve(ExpenseRole(posted.Category));
            if (expense.IsFailure)
            {
                return Refuse(expense);
            }

            var asset = chart.Resolve(MoneyRole(posted.Method));
            if (asset.IsFailure)
            {
                return Refuse(asset);
            }

            lines.Add(JournalLine.DebitOf(expense.Value, posted.Amount.Amount, posted.Amount.Currency));
            lines.Add(JournalLine.CreditOf(asset.Value, posted.Amount.Amount, posted.Amount.Currency));
            return Result.Success();
        });
    }

    /// <summary>The account role of a payment method. Only cash is the cash account; a card and the bank are both the bank account.</summary>
    private static string MoneyRole(string method) => method == PaymentMethods.Cash ? "cash" : "bank";

    /// <summary>Money received on an order before its invoice: a debt to the customer, not a payment of a receivable.</summary>
    public static Result<JournalPosting> For(AdvanceReceived posted, Chart chart, Currency baseCurrency) =>
        Settlement(
            Advance,
            posted.AdvanceId,
            PostingTexts.Advance(chart.Language, posted.Method),
            posted.AdvanceDate,
            posted.Method,
            posted.Amount,
            chart,
            baseCurrency,
            CustomerAdvances,
            moneyIn: true);

    /// <summary>Advance money given back: the received advance's entry with the sides swapped.</summary>
    public static Result<JournalPosting> For(AdvanceRefunded posted, Chart chart, Currency baseCurrency) =>
        Settlement(
            AdvanceRefund,
            posted.RefundId,
            PostingTexts.AdvanceRefund(chart.Language, posted.Method),
            posted.RefundDate,
            posted.Method,
            posted.Amount,
            chart,
            baseCurrency,
            CustomerAdvances,
            moneyIn: false);

    /// <summary>What a till or the bank held on the day the company started here, against the opening balances.</summary>
    public static Result<JournalPosting> For(OpeningMoneyRecorded posted, Chart chart, Currency baseCurrency) =>
        Settlement(
            Opening,
            posted.OpeningId,
            PostingTexts.OpeningMoney(chart.Language, posted.Method),
            posted.OpeningDate,
            posted.Method,
            posted.Amount,
            chart,
            baseCurrency,
            OpeningBalance,
            moneyIn: true);

    /// <summary>Cash taken to the bank or fetched from it: one money account up, the other down.</summary>
    public static Result<JournalPosting> For(MoneyTransferred posted, Chart chart, Currency baseCurrency) =>
        Settlement(
            Transfer,
            posted.TransferId,
            PostingTexts.Transfer(chart.Language, posted.Number, posted.ToMethod),
            posted.TransferDate,
            posted.ToMethod,
            posted.Amount,
            chart,
            baseCurrency,
            MoneyRole(posted.FromMethod),
            moneyIn: true);

    /// <summary>Money the owner put in or took out: against an account of its own, never an income or an expense.</summary>
    public static Result<JournalPosting> For(OwnerMoneyRecorded posted, Chart chart, Currency baseCurrency) =>
        Settlement(
            OwnerMoney,
            posted.OwnerMoneyId,
            PostingTexts.OwnerMoney(chart.Language, posted.Number, posted.MoneyIn),
            posted.MoneyDate,
            posted.Method,
            posted.Amount,
            chart,
            baseCurrency,
            OwnerMoneyRole,
            posted.MoneyIn);

    /// <summary>A supplier paid for goods received: the debt goes down, and so does the till or the bank.</summary>
    public static Result<JournalPosting> For(SupplierPaid posted, Chart chart, Currency baseCurrency) =>
        Settlement(
            SupplierPayment,
            posted.PaymentId,
            PostingTexts.SupplierPayment(chart.Language, posted.Number),
            posted.PaymentDate,
            posted.Method,
            posted.Amount,
            chart,
            baseCurrency,
            SupplierDebts,
            moneyIn: false);

    /// <summary>An invoice paid from an advance: the debt to the customer and the customer's debt go down together; no money moves.</summary>
    public static Result<JournalPosting> For(AdvanceApplied posted, Chart chart, Currency baseCurrency, string? invoiceNumber = null)
    {
        if (posted.Amount.Currency != baseCurrency)
        {
            return Mismatch(posted.Amount.Currency, baseCurrency);
        }

        return Build(
            posted.ApplicationDate,
            AdvanceApplication,
            posted.ApplicationId,
            PostingTexts.AdvanceApplied(chart.Language, invoiceNumber),
            posted.Amount.Currency,
            lines =>
            {
                var advances = chart.Resolve(CustomerAdvances);
                if (advances.IsFailure)
                {
                    return Refuse(advances);
                }

                var receivables = chart.Resolve(Receivables);
                if (receivables.IsFailure)
                {
                    return Refuse(receivables);
                }

                lines.Add(JournalLine.DebitOf(advances.Value, posted.Amount.Amount, posted.Amount.Currency));
                lines.Add(JournalLine.CreditOf(receivables.Value, posted.Amount.Amount, posted.Amount.Currency));
                return Result.Success();
            });
    }

    /// <summary>
    /// A debt from before the money start date: receivables against the opening balances account, never against revenue, which was
    /// earned and declared in the company's earlier books.
    /// </summary>
    public static Result<JournalPosting> For(CustomerOpeningDebtRecorded posted, Chart chart, Currency baseCurrency)
    {
        if (posted.Amount.Currency != baseCurrency)
        {
            return Mismatch(posted.Amount.Currency, baseCurrency);
        }

        var description = PostingTexts.OpeningDebt(chart.Language, posted.Number);
        return Build(posted.EntryDate, OpeningReceivable, posted.DebtId, description, posted.Amount.Currency, lines =>
        {
            var receivables = chart.Resolve(Receivables);
            if (receivables.IsFailure)
            {
                return Refuse(receivables);
            }

            var opening = chart.Resolve("opening_balance");
            if (opening.IsFailure)
            {
                return Refuse(opening);
            }

            lines.Add(JournalLine.DebitOf(receivables.Value, posted.Amount.Amount, posted.Amount.Currency));
            lines.Add(JournalLine.CreditOf(opening.Value, posted.Amount.Amount, posted.Amount.Currency));
            return Result.Success();
        });
    }

    /// <summary>
    /// What a customer had paid in advance before the money start date: the opening balances account against what the company owes such
    /// customers. No till and no bank: the money is inside their opening figures.
    /// </summary>
    public static Result<JournalPosting> For(CustomerOpeningAdvanceRecorded posted, Chart chart, Currency baseCurrency)
    {
        if (posted.Amount.Currency != baseCurrency)
        {
            return Mismatch(posted.Amount.Currency, baseCurrency);
        }

        var description = PostingTexts.OpeningAdvance(chart.Language, posted.Number);
        return Build(posted.EntryDate, OpeningAdvance, posted.AdvanceId, description, posted.Amount.Currency, lines =>
        {
            var opening = chart.Resolve(OpeningBalance);
            if (opening.IsFailure)
            {
                return Refuse(opening);
            }

            var advances = chart.Resolve(CustomerAdvances);
            if (advances.IsFailure)
            {
                return Refuse(advances);
            }

            lines.Add(JournalLine.DebitOf(opening.Value, posted.Amount.Amount, posted.Amount.Currency));
            lines.Add(JournalLine.CreditOf(advances.Value, posted.Amount.Amount, posted.Amount.Currency));
            return Result.Success();
        });
    }

    /// <summary>What the company owed a supplier before the money start date: the opening balances account against the debts to suppliers.</summary>
    public static Result<JournalPosting> For(SupplierOpeningDebtRecorded posted, Chart chart, Currency baseCurrency)
    {
        if (posted.Amount.Currency != baseCurrency)
        {
            return Mismatch(posted.Amount.Currency, baseCurrency);
        }

        var description = PostingTexts.SupplierOpeningDebt(chart.Language);
        return Build(posted.EntryDate, OpeningPayable, posted.DebtId, description, posted.Amount.Currency, lines =>
        {
            var opening = chart.Resolve(OpeningBalance);
            if (opening.IsFailure)
            {
                return Refuse(opening);
            }

            var debts = chart.Resolve(SupplierDebts);
            if (debts.IsFailure)
            {
                return Refuse(debts);
            }

            lines.Add(JournalLine.DebitOf(opening.Value, posted.Amount.Amount, posted.Amount.Currency));
            lines.Add(JournalLine.CreditOf(debts.Value, posted.Amount.Amount, posted.Amount.Currency));
            return Result.Success();
        });
    }

    /// <summary>Money against the account of <paramref name="counterRole"/>. Only cash is the cash account; a card and the bank are both the bank account.</summary>
    private static Result<JournalPosting> Settlement(
        string sourceType,
        Guid sourceId,
        string description,
        DateOnly date,
        string method,
        Money amount,
        Chart chart,
        Currency baseCurrency,
        string counterRole,
        bool moneyIn)
    {
        if (amount.Currency != baseCurrency)
        {
            return Mismatch(amount.Currency, baseCurrency);
        }

        return Build(date, sourceType, sourceId, description, amount.Currency, lines =>
        {
            var asset = chart.Resolve(MoneyRole(method));
            if (asset.IsFailure)
            {
                return Refuse(asset);
            }

            var counter = chart.Resolve(counterRole);
            if (counter.IsFailure)
            {
                return Refuse(counter);
            }

            var (debit, credit) = moneyIn ? (asset.Value, counter.Value) : (counter.Value, asset.Value);
            lines.Add(JournalLine.DebitOf(debit, amount.Amount, amount.Currency));
            lines.Add(JournalLine.CreditOf(credit, amount.Amount, amount.Currency));
            return Result.Success();
        });
    }

    /// <summary>
    /// A warehouse movement: a receipt puts stock in at goods-received-not-invoiced, an issue takes it out at cost of goods sold. A
    /// sales-driven movement is ignored here, because the sales event already carries that cost and posting both would double it.
    /// Opening stock goes against the opening balances account and never against goods received, which would be a debt to a supplier
    /// that does not exist; its cancellation mirrors the stored entry (<see cref="ForOpeningCancel"/>). A count adjustment books the
    /// difference against its own gain or loss role, the side following the sign of the cost. Transfers are not posted: they net to
    /// zero inside the one inventory account. The inventory account moves the way the stock value moves, by the sign of the cost and
    /// never by the kind: with a negative average, a receipt can lower the value and an issue can raise it.
    /// </summary>
    public static Result<JournalPosting> For(StockMoved moved, Chart chart, Currency baseCurrency)
    {
        // Never by today's role mapping: without the opening's own entry there is nothing to mirror.
        if (moved.Kind == StockMovementKinds.OpeningCancel)
        {
            return ForOpeningCancel(moved, [], baseCurrency, chart.Language);
        }

        if (moved.Kind == StockMovementKinds.ReceiptCancel)
        {
            return ForReceiptCancel(moved, chart, baseCurrency);
        }

        if (moved.TotalCost.Currency != baseCurrency)
        {
            return Mismatch(moved.TotalCost.Currency, baseCurrency);
        }

        // An event stored before the company's date travelled with it (a failed posting retried later) keeps the UTC date.
        var date = DateOf(moved);
        var description = moved.Kind == StockMovementKinds.CountAdjustment
            ? PostingTexts.Count(chart.Language, surplus: moved.TotalCost.Amount > 0m)
            : PostingTexts.Stock(chart.Language, moved.Kind);
        return Build(date, SourceTypeOf(moved.Kind), moved.MovementId, description, moved.TotalCost.Currency, lines =>
        {
            if (moved.SourceKey?.StartsWith("sales:", StringComparison.Ordinal) == true)
            {
                return Result.Success();
            }

            var amount = Math.Abs(moved.TotalCost.Amount);
            if (amount == 0m)
            {
                return Result.Success();
            }

            var raisesValue = moved.TotalCost.Amount > 0m;
            if (IsOpening(moved.Kind))
            {
                var held = chart.Resolve("inventory");
                if (held.IsFailure)
                {
                    return Refuse(held);
                }

                var opening = chart.Resolve("opening_balance");
                if (opening.IsFailure)
                {
                    return Refuse(opening);
                }

                lines.Add(JournalLine.DebitOf(held.Value, amount, moved.TotalCost.Currency));
                lines.Add(JournalLine.CreditOf(opening.Value, amount, moved.TotalCost.Currency));
                return Result.Success();
            }

            if (moved.Kind == StockMovementKinds.Receipt)
            {
                var stock = chart.Resolve("inventory");
                if (stock.IsFailure)
                {
                    return Refuse(stock);
                }

                var grni = chart.Resolve(SupplierDebts);
                if (grni.IsFailure)
                {
                    return Refuse(grni);
                }

                lines.Add(JournalLine.DebitOf(raisesValue ? stock.Value : grni.Value, amount, moved.TotalCost.Currency));
                lines.Add(JournalLine.CreditOf(raisesValue ? grni.Value : stock.Value, amount, moved.TotalCost.Currency));
                return Result.Success();
            }

            if (moved.Kind == StockMovementKinds.Issue)
            {
                var cogs = chart.Resolve("cogs");
                if (cogs.IsFailure)
                {
                    return Refuse(cogs);
                }

                var inventory = chart.Resolve("inventory");
                if (inventory.IsFailure)
                {
                    return Refuse(inventory);
                }

                lines.Add(JournalLine.DebitOf(raisesValue ? inventory.Value : cogs.Value, amount, moved.TotalCost.Currency));
                lines.Add(JournalLine.CreditOf(raisesValue ? cogs.Value : inventory.Value, amount, moved.TotalCost.Currency));
                return Result.Success();
            }

            if (moved.Kind == StockMovementKinds.CountAdjustment)
            {
                // The sign of the cost, never of the quantity: with negative stock a count can lower the quantity and raise the value.
                var gain = moved.TotalCost.Amount > 0m;
                var stock = chart.Resolve("inventory");
                if (stock.IsFailure)
                {
                    return Refuse(stock);
                }

                // Not "inventory_gain": a report reads every role starting "inventory_" as part of the inventory account.
                var counter = chart.Resolve(gain ? "stock_count_gain" : "stock_count_loss");
                if (counter.IsFailure)
                {
                    return Refuse(counter);
                }

                lines.Add(JournalLine.DebitOf(gain ? stock.Value : counter.Value, amount, moved.TotalCost.Currency));
                lines.Add(JournalLine.CreditOf(gain ? counter.Value : stock.Value, amount, moved.TotalCost.Currency));
            }

            return Result.Success();
        });
    }

    /// <summary>
    /// The cancellation of a goods receipt: the receipt's own cost (<c>ReceiptCost</c>, c) leaves GRNI, what stock still holds
    /// (<c>-TotalCost</c>, v) leaves inventory, and the difference (<c>d = c - v</c>) goes to COGS with the sign that balances the
    /// entry. Zero lines are left out, and the entry is empty only when c and v are both zero.
    /// </summary>
    private static Result<JournalPosting> ForReceiptCancel(StockMoved moved, Chart chart, Currency baseCurrency)
    {
        if (moved.TotalCost.Currency != baseCurrency)
        {
            return Mismatch(moved.TotalCost.Currency, baseCurrency);
        }

        if (moved.ReceiptCost is not { } receiptCost)
        {
            return Result.Failure<JournalPosting>(new Error(
                "ledger.receipt_cost_invalid",
                "A cancelled receipt movement requires the receipt's cost."));
        }

        if (receiptCost.Currency != baseCurrency)
        {
            return Mismatch(receiptCost.Currency, baseCurrency);
        }

        if (receiptCost.Amount < 0m)
        {
            return Result.Failure<JournalPosting>(new Error(
                "ledger.receipt_cost_invalid",
                "A cancelled receipt movement's receipt cost cannot be negative."));
        }

        if (moved.TotalCost.Amount > 0m)
        {
            return Result.Failure<JournalPosting>(new Error(
                "ledger.receipt_cost_invalid",
                "A cancelled receipt movement's stock cost cannot be positive."));
        }

        var date = DateOf(moved);
        var description = PostingTexts.Stock(chart.Language, moved.Kind);
        var receiptAmount = receiptCost.Amount;
        var stockAmount = -moved.TotalCost.Amount;
        return Build(date, InventoryMovement, moved.MovementId, description, baseCurrency, lines =>
        {
            if (receiptAmount == 0m && stockAmount == 0m)
            {
                return Result.Success();
            }

            if (receiptAmount > 0m)
            {
                var grni = chart.Resolve("grni");
                if (grni.IsFailure)
                {
                    return Refuse(grni);
                }

                lines.Add(JournalLine.DebitOf(grni.Value, receiptAmount, baseCurrency));
            }

            if (stockAmount > 0m)
            {
                var stock = chart.Resolve("inventory");
                if (stock.IsFailure)
                {
                    return Refuse(stock);
                }

                lines.Add(JournalLine.CreditOf(stock.Value, stockAmount, baseCurrency));
            }

            var difference = receiptAmount - stockAmount;
            if (difference != 0m)
            {
                var cogs = chart.Resolve("cogs");
                if (cogs.IsFailure)
                {
                    return Refuse(cogs);
                }

                lines.Add(difference > 0m
                    ? JournalLine.CreditOf(cogs.Value, difference, baseCurrency)
                    : JournalLine.DebitOf(cogs.Value, -difference, baseCurrency));
            }

            return Result.Success();
        });
    }

    /// <summary>
    /// The cancellation of an opening movement: the lines its entry stored, with the sides swapped, so the accounts it was booked to
    /// are the accounts it leaves, whatever the roles point at now. While that entry is not posted the cancellation is refused and
    /// waits among the posting failures, to be retried after the opening's own.
    /// </summary>
    public static Result<JournalPosting> ForOpeningCancel(
        StockMoved moved,
        IReadOnlyList<JournalLine> booked,
        Currency baseCurrency,
        string language)
    {
        if (moved.TotalCost.Currency != baseCurrency)
        {
            return Mismatch(moved.TotalCost.Currency, baseCurrency);
        }

        var date = DateOf(moved);
        var description = PostingTexts.Stock(language, moved.Kind);
        return Build(date, InventoryOpening, moved.MovementId, description, moved.TotalCost.Currency, lines =>
        {
            // A movement without a value booked nothing, so there is nothing to take back.
            if (moved.TotalCost.Amount == 0m)
            {
                return Result.Success();
            }

            if (booked.Count == 0)
            {
                return Result.Failure(new Error(
                    "ledger.original_entry_missing",
                    "The entry of the opening stock being cancelled is not posted. Retry the opening's posting first, then this one."));
            }

            lines.AddRange(booked.Select(line => line.Mirror()));
            return Result.Success();
        });
    }

    private static DateOnly DateOf(StockMoved moved) =>
        moved.DocumentDate ?? DateOnly.FromDateTime(moved.OccurredAt.UtcDateTime);

    /// <summary>A failed role resolution is the refusal, reported as the chart names it: unmapped, or mapped to an inactive account.</summary>
    private static Result Refuse(Result<AccountCode> resolved) => Result.Failure(resolved.Error!);

    private static Result<JournalPosting> Build(
        DateOnly date,
        string sourceType,
        Guid sourceEventId,
        string description,
        Currency currency,
        Func<List<JournalLine>, Result> build)
    {
        var lines = new List<JournalLine>();
        if (build(lines) is { IsFailure: true } failure)
        {
            return Result.Failure<JournalPosting>(failure.Error!);
        }

        // One line per account and side: a document with three goods lines at one rate posts one revenue line.
        var merged = lines
            .GroupBy(line => (line.Account, IsDebit: line.Debit != 0m))
            .Select(group => new JournalLine(
                group.Key.Account,
                group.Sum(line => line.Debit),
                group.Sum(line => line.Credit),
                group.First().Currency))
            .Where(line => line.Debit != 0m || line.Credit != 0m)
            .ToList();

        return Result.Success(new JournalPosting(date, description, sourceType, sourceEventId, merged));
    }

    private static Result<JournalPosting> Mismatch(Currency currency, Currency baseCurrency) =>
        Result.Failure<JournalPosting>(new Error(
            "ledger.currency_mismatch",
            $"The document is in {currency} and the company's base currency is {baseCurrency}; v0.1 keeps one currency."));

    private static void Receivable(List<JournalLine> lines, Money gross, bool debit, AccountCode account)
    {
        if (gross.Amount == 0m)
        {
            return;
        }

        lines.Add(debit
            ? JournalLine.DebitOf(account, gross.Amount, gross.Currency)
            : JournalLine.CreditOf(account, gross.Amount, gross.Currency));
    }

    /// <summary>Resolves the revenue role of one posting line and adds it; an unresolvable role is a refusal, never a dropped line.</summary>
    private static Result RevenueOf(List<JournalLine> lines, SalesPostingLine posting, bool credit, Chart chart)
    {
        var role = posting.ProductKind == "service" ? "revenue_services" : "revenue_goods";
        var resolved = chart.Resolve(role, posting.VatRateCode);
        if (resolved.IsFailure)
        {
            return Refuse(resolved);
        }

        if (posting.Net.Amount != 0m)
        {
            lines.Add(credit
                ? JournalLine.CreditOf(resolved.Value, posting.Net.Amount, posting.Net.Currency)
                : JournalLine.DebitOf(resolved.Value, posting.Net.Amount, posting.Net.Currency));
        }

        return Result.Success();
    }

    /// <summary>Resolves the output-VAT role of one posting line and adds it; an unresolvable role is a refusal.</summary>
    private static Result OutputVatOf(List<JournalLine> lines, SalesPostingLine posting, bool credit, Chart chart)
    {
        if (posting.Vat.Amount == 0m)
        {
            return Result.Success();
        }

        var resolved = chart.Resolve("vat_output", posting.VatRateCode);
        if (resolved.IsFailure)
        {
            return Refuse(resolved);
        }

        lines.Add(credit
            ? JournalLine.CreditOf(resolved.Value, posting.Vat.Amount, posting.Vat.Currency)
            : JournalLine.DebitOf(resolved.Value, posting.Vat.Amount, posting.Vat.Currency));
        return Result.Success();
    }

    private static Result CostOfGoods(List<JournalLine> lines, Money cost, Chart chart, bool mirror = false)
    {
        if (cost.Amount == 0m)
        {
            return Result.Success();
        }

        var cogs = chart.Resolve("cogs");
        if (cogs.IsFailure)
        {
            return Refuse(cogs);
        }

        var stock = chart.Resolve("inventory");
        if (stock.IsFailure)
        {
            return Refuse(stock);
        }

        // A negative cost (stock issued below a negative average) flips the sides the document would take; the amounts stay positive.
        var intoStock = mirror != cost.Amount < 0m;
        var amount = Math.Abs(cost.Amount);
        lines.Add(JournalLine.DebitOf(intoStock ? stock.Value : cogs.Value, amount, cost.Currency));
        lines.Add(JournalLine.CreditOf(intoStock ? cogs.Value : stock.Value, amount, cost.Currency));
        return Result.Success();
    }
}
