using System.Globalization;
using ErpCore.Infrastructure.Idempotency;
using ErpCore.Infrastructure.Records;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Parties.Contracts;
using ErpCore.Modules.Payments.Application;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Modules.Payments.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Wolverine.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// Writes and takes back the old advances of customers. A save holds the company's closing date lock shared, so the start date cannot move
/// under it (a move holds that lock alone), then the lock of each customer's old advances, so two saves cannot both write one number and
/// nothing changes an advance while it is taken back.
/// </summary>
internal sealed class OpeningAdvanceService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IMoneyStartQuery companyStart,
    IVatStatusQuery vat,
    IPartyQuery parties,
    ICustomerAdvanceReadiness advancesAccount,
    IOpeningDebtReadiness openingAccount,
    ILedgerBalanceQuery ledger,
    ISalesInvoiceQuery invoices,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency) : IOpeningAdvanceService
{
    public const int MaxLines = 100;

    private static readonly Error CountryUnsupported = new(
        "payments.opening_advance_country_unsupported",
        "Advances from an old program can be entered by a company in Azerbaijan or Ukraine.");

    private static readonly Error VatPayer = new(
        "payments.opening_advance_vat_payer",
        "Advances from an old program can be entered only by companies that are not VAT payers, for now.");

    private static readonly Error NoAccount = new(
        "payments.opening_advance_no_account",
        "This company's chart of accounts has no account for money customers paid in advance. Advances from the old program cannot be entered "
            + "until one is set. The administrator sets it together with the accountant.");

    private static readonly Error StartMissing = new("payments.start_date_missing", "Set the company's start date first.");

    private static readonly Error LinesInvalid = new(
        "payments.opening_advance_lines_invalid",
        $"Save from 1 to {MaxLines} old advances at once.");

    internal static readonly Error NotFound = new("payments.opening_advance_not_found", "This old advance was not found.");

    internal static readonly Error AlreadyReversed = new("payments.already_reversed", "This old advance is already reversed.");

    private static readonly Error NotReversible = PaymentsService.NotReversible;

    internal static readonly Error NotInTheBooks = new(
        "payments.original_not_booked",
        "This advance is not in the books yet. If its posting failed, retry it first.");

    public async Task<Result<IReadOnlyList<OpeningAdvanceView>>> ListAsync(Guid? customerId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is null)
        {
            return Result.Failure<IReadOnlyList<OpeningAdvanceView>>(PaymentsService.TenantRequired);
        }

        var advances = await OpeningAdvanceMoney.ListAsync(db, customerId, null, cancellationToken);
        var names = await parties.GetNamesAsync([.. advances.Select(row => row.Advance.CustomerId).Distinct()], cancellationToken);
        var uses = (await OpeningAdvanceMoney.StandingUses(db)
                .Where(use => customerId == null || use.CustomerId == customerId)
                .OrderBy(use => use.Date)
                .ThenBy(use => use.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(use => use.OpeningAdvanceId!.Value);
        var numbers = await OpeningAdvanceMoney.NumbersAsync(invoices, uses.SelectMany(group => group), cancellationToken);
        var giveBacks = (await OpeningAdvanceMoney.StandingGiveBacks(db)
                .Where(row => customerId == null || row.CustomerId == customerId)
                .OrderBy(row => row.Date)
                .ThenBy(row => row.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(row => row.OpeningAdvanceId!.Value);
        var posted = new HashSet<Guid>(
            await ledger.PostedSourceIdsAsync(LedgerSourceTypes.OpeningAdvance, null, null, cancellationToken));
        var failed = new HashSet<Guid>(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.OpeningAdvance, cancellationToken));

        return Result.Success<IReadOnlyList<OpeningAdvanceView>>(
        [
            .. advances.Select(row => View(
                row.Advance,
                names.GetValueOrDefault(row.Advance.CustomerId, row.Advance.CustomerId.ToString()),
                posted.Contains(row.Advance.Id.Value) ? BookStates.Posted
                    : failed.Contains(row.Advance.Id.Value) ? BookStates.Failed
                    : BookStates.Pending,
                row.Left,
                [
                    .. uses[row.Advance.Id].Select(use => new OpeningAdvanceUseView(
                        use.Id.Value, use.InvoiceId, numbers.GetValueOrDefault(use.InvoiceId, string.Empty), use.Date, use.Amount)),
                ],
                [
                    .. giveBacks[row.Advance.Id].Select(back => new OpeningAdvanceGiveBackView(
                        back.Id.Value, back.Date, back.Method, back.Amount, back.WarehouseId)),
                ])),
        ]);
    }

    public async Task<Result<OpeningAdvancesSaved>> RecordAsync(
        IReadOnlyList<OpeningAdvanceLine> lines, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<OpeningAdvancesSaved>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<OpeningAdvancesSaved>(PaymentsService.ActorRequired);
        }

        // Before the chart is asked, as for old debts: a Polish or German chart is not made for these entries.
        if (!OpeningBalanceCountries.All.Contains(profile.CountryCode, StringComparer.Ordinal))
        {
            return Result.Failure<OpeningAdvancesSaved>(CountryUnsupported);
        }

        if (lines.Count is < 1 or > MaxLines)
        {
            return Result.Failure<OpeningAdvancesSaved>(LinesInvalid);
        }

        if (await ChartRefusalAsync(cancellationToken) is { } unready)
        {
            return Result.Failure<OpeningAdvancesSaved>(unready);
        }

        // Every wrong line is found before the save is refused, so one answer names them all (decision 174).
        var faults = new LineFaults();
        var typed = lines.Select((line, index) => Read(line, index, profile.CountryCode, faults)).ToList();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (await companyStart.CompanyStartAsync(cancellationToken) is not { } start)
        {
            return Result.Failure<OpeningAdvancesSaved>(StartMissing);
        }

        if (Closed(start, closing) is { } closed)
        {
            return Result.Failure<OpeningAdvancesSaved>(closed);
        }

        if (await vat.IsPayerOnAsync(start, cancellationToken)
            || await vat.IsPayerOnAsync(CompanyTime.Today(clock.UtcNow, profile.TimeZone), cancellationToken))
        {
            return Result.Failure<OpeningAdvancesSaved>(VatPayer);
        }

        for (var index = 0; index < typed.Count; index++)
        {
            if (typed[index].DocumentDate >= start)
            {
                DateInvalid(faults, index, start);
            }
        }

        // In one order for every save, so two batches that share customers cannot wait for each other.
        var customers = typed.Select(line => line.CustomerId).Distinct().Order().ToList();
        foreach (var customer in customers)
        {
            await OpeningAdvanceMoney.LockAsync(db, tenantId, customer, cancellationToken);
        }

        var names = await CustomersAsync(customers, typed, faults, cancellationToken);
        await FindDuplicatesAsync(customers, names, typed, faults, cancellationToken);
        if (faults.Any)
        {
            return Result.Failure<OpeningAdvancesSaved>(faults.Refusal());
        }

        var rows = new List<OpeningAdvanceView>(typed.Count);
        foreach (var line in typed)
        {
            var amount = new Money(line.Amount, profile.BaseCurrency);
            var advance = CustomerOpeningAdvance.Record(
                tenantId, line.CustomerId, line.Number!, line.DocumentDate ?? start.AddDays(-1), amount, start, clock.UtcNow, actor);
            db.CustomerOpeningAdvances.Add(advance);
            await outbox.PublishAsync(new CustomerOpeningAdvanceRecorded(
                advance.Id.Value, tenantId, advance.CustomerId, advance.OldNumber, start, amount, actor));
            rows.Add(View(advance, names[advance.CustomerId], BookStates.Pending, advance.Amount, [], []));
        }

        // The answer's key, the rows and the envelopes commit together.
        var saved = new OpeningAdvancesSaved(rows);
        await idempotency.RecordAsync(db, saved);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(saved);
    }

    public async Task<Result<OpeningAdvanceView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<OpeningAdvanceView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<OpeningAdvanceView>(PaymentsService.ActorRequired);
        }

        if (PaymentsService.Reason(reason) is not { } why)
        {
            return Result.Failure<OpeningAdvanceView>(PaymentsService.ReasonInvalid);
        }

        // The row never changes, so what is read here is still true under the lock.
        var rowId = new CustomerOpeningAdvanceId(id);
        var original = await db.CustomerOpeningAdvances.AsNoTracking().SingleOrDefaultAsync(row => row.Id == rowId, cancellationToken);
        if (original is null)
        {
            return Result.Failure<OpeningAdvanceView>(NotFound);
        }

        if (original.ReversesId is not null)
        {
            return Result.Failure<OpeningAdvanceView>(NotReversible);
        }

        // The ledger mirrors the lines it stored, so there is nothing to take back before it has them.
        if (!(await ledger.PostedSourceIdsAsync(
                LedgerSourceTypes.OpeningAdvance, original.EntryDate, original.EntryDate, cancellationToken)).Contains(id))
        {
            return Result.Failure<OpeningAdvanceView>(NotInTheBooks);
        }

        var names = await parties.GetNamesAsync([original.CustomerId], cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

        // Dated the advance's own day whatever today is, so in a closed period the closing date moves back first.
        if (Closed(original.EntryDate, closing) is { } closed)
        {
            return Result.Failure<OpeningAdvanceView>(closed);
        }

        // The lock a use and a give-back take too, so none can slip in between the question and the undo.
        await OpeningAdvanceMoney.LockAsync(db, tenantId, original.CustomerId, cancellationToken);
        if (await db.CustomerOpeningAdvances.AnyAsync(row => row.ReversesId == rowId, cancellationToken))
        {
            return Result.Failure<OpeningAdvanceView>(AlreadyReversed);
        }

        var customerName = names.GetValueOrDefault(original.CustomerId, original.CustomerId.ToString());
        var uses = await OpeningAdvanceMoney.StandingUses(db).Where(use => use.OpeningAdvanceId == rowId).ToListAsync(cancellationToken);
        var givenBack = await OpeningAdvanceMoney.StandingGiveBacks(db)
            .Where(row => row.OpeningAdvanceId == rowId)
            .Select(row => row.Date)
            .Distinct()
            .OrderBy(date => date)
            .ToListAsync(cancellationToken);
        if (uses.Count > 0 || givenBack.Count > 0)
        {
            var numbers = await OpeningAdvanceMoney.NumbersAsync(invoices, uses, cancellationToken);
            return Result.Failure<OpeningAdvanceView>(InUse(
                original.OldNumber, customerName, [.. numbers.Values.Order(StringComparer.Ordinal)], [.. givenBack.Select(Text)]));
        }

        var reversal = original.Reverse(why, clock.UtcNow, actor);
        db.CustomerOpeningAdvances.Add(reversal);
        await outbox.PublishAsync(new CustomerOpeningAdvanceReversed(
            reversal.Id.Value,
            tenantId,
            original.Id.Value,
            reversal.EntryDate,
            new Money(original.Amount, new Currency(original.Currency)),
            actor));

        var view = View(reversal, customerName, BookStates.Pending);
        await idempotency.RecordAsync(db, view);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    /// <summary>Why the chart cannot take the entry: it needs an account for the advances and one for the opening balances.</summary>
    private async Task<Error?> ChartRefusalAsync(CancellationToken cancellationToken)
    {
        if (await advancesAccount.CheckAsync(cancellationToken) is { IsFailure: true } unmapped)
        {
            return unmapped.Error!.Code == "ledger.role_unmapped" ? NoAccount : unmapped.Error;
        }

        return await openingAccount.CheckAsync(cancellationToken) is { IsFailure: true } unready ? unready.Error : null;
    }

    /// <summary>The names of the customers who can have an old advance; the lines of the others are said in <paramref name="faults"/>.</summary>
    private async Task<Dictionary<Guid, string>> CustomersAsync(
        List<Guid> customers, List<TypedAdvance> typed, LineFaults faults, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string>();
        var known = await parties.GetManyAsync(customers, cancellationToken);
        for (var index = 0; index < typed.Count; index++)
        {
            var party = known.GetValueOrDefault(typed[index].CustomerId);
            if (party is null)
            {
                faults.Add(index, "customerId", "payments.customer_not_found", $"Line {index + 1}: this customer was not found.");
            }
            else if (party.IsRetailBuyer)
            {
                faults.Add(
                    index,
                    "customerId",
                    "payments.retail_buyer_no_advance",
                    $"Line {index + 1}, {party.Name}: the retail buyer of a shop has no advance. Choose a named customer, or take the line out.",
                    party.Name);
            }
            else if (!party.IsCustomer || !party.IsActive)
            {
                faults.Add(
                    index,
                    "customerId",
                    "payments.opening_advance_customer_not_allowed",
                    $"Line {index + 1}, {party.Name}: not an active customer. Choose an active customer, or take the line out.",
                    party.Name);
            }
            else
            {
                names[typed[index].CustomerId] = party.Name;
            }
        }

        return names;
    }

    /// <summary>A number is written once for a customer; of two lines with one number only the later is wrong.</summary>
    private async Task FindDuplicatesAsync(
        List<Guid> customers,
        Dictionary<Guid, string> names,
        List<TypedAdvance> typed,
        LineFaults faults,
        CancellationToken cancellationToken)
    {
        var standing = await db.StandingOpeningAdvances()
            .Where(advance => customers.Contains(advance.CustomerId))
            .Select(advance => new { advance.CustomerId, advance.OldNumber })
            .ToListAsync(cancellationToken);
        var written = standing.Select(advance => (advance.CustomerId, OldDebtNumbers.Fold(advance.OldNumber))).ToHashSet();
        var here = new HashSet<(Guid, string)>();
        for (var index = 0; index < typed.Count; index++)
        {
            var line = typed[index];
            if (line.Number is not { } number || !names.TryGetValue(line.CustomerId, out var name))
            {
                continue;
            }

            var key = (line.CustomerId, OldDebtNumbers.Fold(number));
            var twice = !here.Add(key);
            if (written.Contains(key) || twice)
            {
                faults.Add(
                    index,
                    "number",
                    "payments.opening_advance_duplicate",
                    written.Contains(key)
                        ? $"Line {index + 1}: {name} already has the old advance {number}. Write another number, or take the line out."
                        : $"Line {index + 1}: the old advance {number} of {name} is here more than once. Keep one line of it.",
                    name);
            }
        }
    }

    /// <summary>
    /// The refusal to take back an advance that is no longer whole. It names both at once (decision 174): the invoices that use it and the
    /// days money was given back, each of which is undone in its own place. It says no sum.
    /// </summary>
    private static Error InUse(
        string number, string customer, IReadOnlyList<string> invoiceNumbers, IReadOnlyList<string> givenBackOn)
    {
        var said = new List<string>(2);
        if (invoiceNumbers.Count > 0)
        {
            said.Add($"The old advance {number} of {customer} is used on {string.Join(", ", invoiceNumbers)}. Open the invoice and take the use "
                + "back first, then take back the advance.");
        }

        if (givenBackOn.Count > 0)
        {
            said.Add($"Money of the old advance {number} of {customer} was given back on {string.Join(", ", givenBackOn)}. If that was a "
                + "mistake, undo it first, then take back the advance.");
        }

        return new Error(
            "payments.opening_advance_in_use",
            string.Join(' ', said),
            Extensions: new Dictionary<string, object?>
            {
                ["advance"] = number,
                ["customer"] = customer,
                ["invoices"] = invoiceNumbers,
                ["givenBackOn"] = givenBackOn,
            });
    }

    /// <summary>
    /// The closed period's own refusal, with its code and data; only the words differ, because no other date can be chosen for an old
    /// advance.
    /// </summary>
    private static Error? Closed(DateOnly entryDate, LockedClosingDate closing) =>
        ClosedPeriod.Refusal(entryDate, closing) is { } refusal
            ? refusal with
            {
                Message = $"The books are closed until {Text(closing.Until!.Value)}, and old advances are dated the start date, "
                    + $"{Text(entryDate)}. Move the closing date back first, then close the period again.",
            }
            : null;

    /// <summary>One typed line; a field that is wrong is left empty here and said in <paramref name="faults"/>.</summary>
    private static TypedAdvance Read(OpeningAdvanceLine line, int index, string country, LineFaults faults)
    {
        string? number = line.Number?.Trim();
        if (string.IsNullOrEmpty(number))
        {
            number = OldAdvanceNumbers.WithoutNumberIn(country);
        }
        else if (!OldDebtRules.IsNumber(number))
        {
            number = null;
            faults.Add(
                index,
                "number",
                "payments.opening_advance_number_invalid",
                $"Line {index + 1}: write the old document number in up to {OldDebtRules.MaxNumberLength} characters, or leave it empty.");
        }

        DateOnly? documentDate = null;
        if (!string.IsNullOrEmpty(line.DocumentDate))
        {
            if (PaymentsService.TryParseDate(line.DocumentDate, out var document) && document >= OldDebtRules.Earliest)
            {
                documentDate = document;
            }
            else
            {
                DateInvalid(faults, index, start: null);
            }
        }

        if (!PaymentsService.IsAmount(line.Amount))
        {
            faults.Add(
                index, "amount", "payments.amount_invalid", $"Line {index + 1}: an amount is above zero, with at most two decimals.");
        }

        return new TypedAdvance(line.CustomerId, number, documentDate, line.Amount);
    }

    private static void DateInvalid(LineFaults faults, int index, DateOnly? start) =>
        faults.Add(
            index,
            "documentDate",
            "payments.opening_advance_date_invalid",
            $"Line {index + 1}: the document date must be from {Text(OldDebtRules.Earliest)} and before the start date"
                + (start is { } day ? $", {Text(day)}." : "."));

    private static string Text(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static OpeningAdvanceView View(
        CustomerOpeningAdvance advance,
        string customerName,
        string books,
        decimal? left = null,
        IReadOnlyList<OpeningAdvanceUseView>? uses = null,
        IReadOnlyList<OpeningAdvanceGiveBackView>? giveBacks = null) => new(
        advance.Id.Value,
        advance.CustomerId,
        customerName,
        advance.OldNumber,
        advance.DocumentDate,
        advance.EntryDate,
        advance.Amount,
        advance.Currency,
        advance.ReversesId?.Value,
        books,
        left,
        uses,
        giveBacks);

    /// <summary>A line as read; no number means it was wrong, no date that the day before the start date stands for it.</summary>
    private sealed record TypedAdvance(Guid CustomerId, string? Number, DateOnly? DocumentDate, decimal Amount);
}
