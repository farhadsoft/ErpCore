using System.Data.Common;
using System.Globalization;
using System.Text;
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
/// Writes and takes back the old debts of customers. A save holds the company's closing date lock shared, so the start date cannot move
/// under it (a move holds that lock alone), then one lock per customer, so two saves cannot both write one old number.
/// </summary>
internal sealed class OpeningDebtService(
    PaymentsDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    IMoneyStartQuery companyStart,
    IVatStatusQuery vat,
    IPartyQuery parties,
    IOpeningDebtReadiness chart,
    ILedgerBalanceQuery ledger,
    IDbContextOutbox<PaymentsDbContext> outbox,
    IIdempotencyRecorder idempotency) : IOpeningDebtService
{
    public const int MaxLines = 100;

    public const int MaxNumberLength = 64;

    private static readonly DateOnly Earliest = new(2000, 1, 1);

    private static readonly Error CountryUnsupported = new(
        "payments.old_debts_country_unsupported",
        "Old debts can be entered by a company in Azerbaijan or Ukraine.");

    private static readonly Error VatPayer = new(
        "payments.old_debts_vat_payer",
        "Old debts can be entered only by companies that are not VAT payers, for now.");

    private static readonly Error StartMissing = new("payments.start_date_missing", "Set the company's start date first.");

    private static readonly Error LinesInvalid = new(
        "payments.opening_debt_lines_invalid",
        $"Save from 1 to {MaxLines} old debts at once.");

    private static readonly Error NotFound = new("payments.opening_debt_not_found", "This old debt was not found.");

    private static readonly Error AlreadyReversed = new("payments.opening_debt_reversed", "This old debt is already reversed.");

    private static readonly Error HasPayments = new(
        "payments.opening_debt_has_payments",
        "Undo the payments on this debt first.");

    private static readonly Error NotInTheBooks = new(
        "payments.opening_debt_not_booked",
        "This debt is not in the books yet. If its posting failed, retry it first.");

    public async Task<Result<IReadOnlyList<OpeningDebtView>>> ListAsync(Guid? customerId, CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is null)
        {
            return Result.Failure<IReadOnlyList<OpeningDebtView>>(PaymentsService.TenantRequired);
        }

        var debts = await db.StandingDebts().AsNoTracking()
            .Where(debt => customerId == null || debt.CustomerId == customerId)
            .OrderBy(debt => debt.DocumentDate)
            .ThenBy(debt => debt.Id)
            .ToListAsync(cancellationToken);
        var names = await parties.GetNamesAsync([.. debts.Select(debt => debt.CustomerId).Distinct()], cancellationToken);
        var posted = new HashSet<Guid>(
            await ledger.PostedSourceIdsAsync(LedgerSourceTypes.OpeningReceivable, null, null, cancellationToken));
        var failed = new HashSet<Guid>(await ledger.FailedSourceIdsAsync(LedgerSourceTypes.OpeningReceivable, cancellationToken));
        var ids = debts.Select(debt => (CustomerOpeningDebtId?)debt.Id).ToList();
        var paid = await db.Payments.AsNoTracking()
            .Where(payment => ids.Contains(payment.OpeningDebtId))
            .GroupBy(payment => payment.OpeningDebtId)
            .Select(group => new { group.Key, Amount = group.Sum(payment => payment.Amount) })
            .ToDictionaryAsync(row => row.Key!.Value, row => row.Amount, cancellationToken);

        return Result.Success<IReadOnlyList<OpeningDebtView>>(
        [
            .. debts.Select(debt => View(
                debt,
                names.GetValueOrDefault(debt.CustomerId, debt.CustomerId.ToString()),
                posted.Contains(debt.Id.Value) ? BookStates.Posted
                    : failed.Contains(debt.Id.Value) ? BookStates.Failed
                    : BookStates.Pending,
                paid.GetValueOrDefault(debt.Id))),
        ]);
    }

    public async Task<Result<OpeningDebtsSaved>> RecordAsync(
        IReadOnlyList<OpeningDebtLine> lines, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId || await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure<OpeningDebtsSaved>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<OpeningDebtsSaved>(PaymentsService.ActorRequired);
        }

        // Before the chart is asked: a Polish or German chart would pass it and then never post the entry.
        if (!OpeningBalanceCountries.All.Contains(profile.CountryCode, StringComparer.Ordinal))
        {
            return Result.Failure<OpeningDebtsSaved>(CountryUnsupported);
        }

        if (lines.Count is < 1 or > MaxLines)
        {
            return Result.Failure<OpeningDebtsSaved>(LinesInvalid);
        }

        // Every wrong line is found before the save is refused, so one answer names them all (decision 174).
        var faults = new LineFaults();
        var typed = lines.Select((line, index) => Read(line, index, faults)).ToList();

        if (await chart.CheckAsync(cancellationToken) is { IsFailure: true } unready)
        {
            return Result.Failure<OpeningDebtsSaved>(unready.Error!);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (await companyStart.CompanyStartAsync(cancellationToken) is not { } start)
        {
            return Result.Failure<OpeningDebtsSaved>(StartMissing);
        }

        if (Closed(start, closing) is { } closed)
        {
            return Result.Failure<OpeningDebtsSaved>(closed);
        }

        if (await vat.IsPayerOnAsync(start, cancellationToken)
            || await vat.IsPayerOnAsync(CompanyTime.Today(clock.UtcNow, profile.TimeZone), cancellationToken))
        {
            return Result.Failure<OpeningDebtsSaved>(VatPayer);
        }

        for (var index = 0; index < typed.Count; index++)
        {
            if (typed[index].DocumentDate >= start)
            {
                DateInvalid(faults, index);
            }
        }

        // In one order for every save, so two batches that share customers cannot wait for each other.
        var customers = typed.Select(debt => debt.CustomerId).Distinct().Order().ToList();
        foreach (var customer in customers)
        {
            await LockAsync($"opening_debt:{tenantId.Value}:{customer}", transaction.GetDbTransaction(), cancellationToken);
        }

        var names = new Dictionary<Guid, string>();
        foreach (var customer in customers)
        {
            var party = await parties.GetAsync(customer, cancellationToken);
            if (party is null)
            {
                OnLinesOf(customer, "payments.customer_not_found", _ => "This customer was not found.");
            }
            else if (party.RetailWarehouseId is not null)
            {
                // Whoever walked in never owes, offered or not (ERPCO-512). A customer is a shop's retail buyer from its first day or never.
                OnLinesOf(
                    customer,
                    "payments.retail_buyer_no_debt",
                    index => $"Line {index + 1}, {party.Name}: the retail buyer of a shop never owes. Choose a named customer, or take the line out.",
                    party.Name);
            }
            else if (!party.IsCustomer || !party.IsActive)
            {
                OnLinesOf(customer, "payments.customer_not_allowed", _ => "This customer cannot carry an old debt.");
            }
            else
            {
                names[customer] = party.Name;
            }
        }

        var written = (await db.StandingDebts()
                .Where(debt => customers.Contains(debt.CustomerId))
                .Select(debt => new { debt.CustomerId, debt.OldNumber })
                .ToListAsync(cancellationToken))
            .Select(debt => (debt.CustomerId, Fold(debt.OldNumber)))
            .ToHashSet();
        for (var index = 0; index < typed.Count; index++)
        {
            var line = typed[index];
            if (line.Number is { } number && names.ContainsKey(line.CustomerId) && !written.Add((line.CustomerId, Fold(number))))
            {
                faults.Add(index, "number", "payments.opening_debt_duplicate", "This old number is already written for this customer.");
            }
        }

        if (faults.Any)
        {
            return Result.Failure<OpeningDebtsSaved>(faults.Refusal());
        }

        var rows = new List<OpeningDebtView>(typed.Count);
        foreach (var line in typed)
        {
            var amount = new Money(line.Amount, profile.BaseCurrency);
            var debt = CustomerOpeningDebt.Record(
                tenantId, line.CustomerId, line.Number!, line.DocumentDate!.Value, line.DueDate, amount, start, clock.UtcNow, actor);
            db.CustomerOpeningDebts.Add(debt);
            await outbox.PublishAsync(new CustomerOpeningDebtRecorded(
                debt.Id.Value, tenantId, debt.CustomerId, debt.OldNumber, start, amount, actor));
            rows.Add(View(debt, names[debt.CustomerId], BookStates.Pending));
        }

        var saved = new OpeningDebtsSaved(rows);

        // The answer's key, the rows and the envelopes commit together.
        await idempotency.RecordAsync(db, saved);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(saved);

        // A customer chosen on several lines is wrong on each of them.
        void OnLinesOf(Guid customer, string code, Func<int, string> message, string? customerName = null)
        {
            for (var index = 0; index < typed.Count; index++)
            {
                if (typed[index].CustomerId == customer)
                {
                    faults.Add(index, "customerId", code, message(index), customerName);
                }
            }
        }
    }

    public async Task<Result<OpeningDebtView>> ReverseAsync(Guid id, string? reason, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<OpeningDebtView>(PaymentsService.TenantRequired);
        }

        if (tenant.UserId is not { } actor)
        {
            return Result.Failure<OpeningDebtView>(PaymentsService.ActorRequired);
        }

        if (PaymentsService.Reason(reason) is not { } why)
        {
            return Result.Failure<OpeningDebtView>(PaymentsService.ReasonInvalid);
        }

        // The row never changes, so what is read here is still true under the lock.
        var rowId = new CustomerOpeningDebtId(id);
        var original = await db.CustomerOpeningDebts.AsNoTracking().SingleOrDefaultAsync(row => row.Id == rowId, cancellationToken);
        if (original is null)
        {
            return Result.Failure<OpeningDebtView>(NotFound);
        }

        if (original.ReversesDebtId is not null)
        {
            return Result.Failure<OpeningDebtView>(AlreadyReversed);
        }

        // The ledger mirrors the lines it stored, so there is nothing to take back before it has them.
        if (!(await ledger.PostedSourceIdsAsync(
                LedgerSourceTypes.OpeningReceivable, original.EntryDate, original.EntryDate, cancellationToken)).Contains(id))
        {
            return Result.Failure<OpeningDebtView>(NotInTheBooks);
        }

        var names = await parties.GetNamesAsync([original.CustomerId], cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);

        // Dated the debt's own day whatever today is, so in a closed period the closing date moves back first.
        if (Closed(original.EntryDate, closing) is { } closed)
        {
            return Result.Failure<OpeningDebtView>(closed);
        }

        // The key a payment on this debt takes too.
        await LockAsync(ReceivableLock.Key(id), transaction.GetDbTransaction(), cancellationToken);
        if (await db.CustomerOpeningDebts.AnyAsync(row => row.ReversesDebtId == rowId, cancellationToken))
        {
            return Result.Failure<OpeningDebtView>(AlreadyReversed);
        }

        // Undone payments add up to nothing with their undos, so only money still on the debt holds it.
        if (await db.Payments.Where(payment => payment.OpeningDebtId == rowId).SumAsync(payment => payment.Amount, cancellationToken) != 0m)
        {
            return Result.Failure<OpeningDebtView>(HasPayments);
        }

        var reversal = original.Reverse(why, clock.UtcNow, actor);
        db.CustomerOpeningDebts.Add(reversal);
        await outbox.PublishAsync(new CustomerOpeningDebtReversed(
            reversal.Id.Value,
            tenantId,
            original.Id.Value,
            reversal.EntryDate,
            new Money(original.Amount, new Currency(original.Currency)),
            actor));

        var view = View(
            reversal, names.GetValueOrDefault(original.CustomerId, original.CustomerId.ToString()), BookStates.Pending);
        await idempotency.RecordAsync(db, view);
        await outbox.SaveChangesAndFlushMessagesAsync(cancellationToken);
        return Result.Success(view);
    }

    private async Task LockAsync(string key, DbTransaction transaction, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({key}))", cancellationToken);

    /// <summary>
    /// The closed period's own refusal, with its code and data; only the words differ, because no other date can be chosen for an old debt.
    /// </summary>
    private static Error? Closed(DateOnly entryDate, LockedClosingDate closing)
    {
        if (ClosedPeriod.Refusal(entryDate, closing) is not { } refusal)
        {
            return null;
        }

        return refusal with
        {
            Message = $"The books are closed until {closing.Until!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}, "
                + $"and old debts are dated the start date, {entryDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}. "
                + "Move the closing date back first, then close the period again.",
        };
    }

    /// <summary>One typed line; a field that is wrong is left empty here and said in <paramref name="faults"/>.</summary>
    private static TypedDebt Read(OpeningDebtLine line, int index, LineFaults faults)
    {
        var number = line.Number?.Trim() ?? string.Empty;
        var numberWrong = number.Length is < 1 or > MaxNumberLength || number.EnumerateRunes().Any(Unprintable);
        if (numberWrong)
        {
            faults.Add(
                index, "number", "payments.opening_debt_number_invalid", $"Write the old document number (up to {MaxNumberLength} characters).");
        }

        DateOnly? documentDate = null;
        if (PaymentsService.TryParseDate(line.DocumentDate, out var document) && document >= Earliest)
        {
            documentDate = document;
        }
        else
        {
            DateInvalid(faults, index);
        }

        DateOnly? dueDate = null;
        if (!string.IsNullOrEmpty(line.DueDate))
        {
            if (!PaymentsService.TryParseDate(line.DueDate, out var due) || due < documentDate)
            {
                faults.Add(index, "dueDate", "payments.opening_debt_due_date_invalid", "The due date cannot be before the document date.");
            }
            else
            {
                dueDate = due;
            }
        }

        if (!PaymentsService.IsAmount(line.Amount))
        {
            faults.Add(index, "amount", "payments.amount_invalid", "An amount is above zero, with at most two decimals.");
        }

        return new TypedDebt(line.CustomerId, numberWrong ? null : number, documentDate, dueDate, line.Amount);
    }

    // The number goes into journal texts and files, so it carries nothing that breaks a line or turns the reading order around.
    // Read by whole characters: the invisible tag characters are two code units each.
    private static bool Unprintable(Rune character) =>
        Rune.IsControl(character)
        || Rune.GetUnicodeCategory(character) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    // Not a search: only ı and İ are one with i here, so "Ş-1" and "S-1" stay two numbers (decision 179 changes what is found).
    private static string Fold(string number) => number.Replace('ı', 'i').Replace('İ', 'i').ToUpperInvariant();

    private static void DateInvalid(LineFaults faults, int index) =>
        faults.Add(index, "documentDate", "payments.opening_debt_date_invalid", "The document date must be before the start date.");

    private static OpeningDebtView View(CustomerOpeningDebt debt, string customerName, string books, decimal paid = 0m) => new(
        debt.Id.Value,
        debt.CustomerId,
        customerName,
        debt.OldNumber,
        debt.DocumentDate,
        debt.DueDate,
        debt.EntryDate,
        debt.Amount,
        paid,
        debt.Amount - paid,
        debt.Currency,
        debt.ReversesDebtId?.Value,
        books);

    private sealed record TypedDebt(Guid CustomerId, string? Number, DateOnly? DocumentDate, DateOnly? DueDate, decimal Amount);
}
