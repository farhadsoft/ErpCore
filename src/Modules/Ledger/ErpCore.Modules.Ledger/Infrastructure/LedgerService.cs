using System.Data;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.Modules.Ledger.Domain;
using ErpCore.Modules.Sales.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The ledger's queries and the two corrections it allows: a reversal of an entry (never an edit) and a retry of a posting the rules
/// refused. The cards are read straight from the append-only journal, the trial balance through <see cref="JournalSums"/>, so
/// they are always the sum of what was posted.
/// </summary>
internal sealed partial class LedgerService(
    LedgerDbContext db,
    ITenantContext tenant,
    IClock clock,
    ITenantProfileQuery profiles,
    IClosingDateLock closingDate,
    LedgerPostingService posting,
    JournalWriter journal,
    JournalSums journalSums,
    UnpostedDocuments unposted,
    IServiceScopeFactory scopes,
    ILogger<LedgerService> logger) : ILedgerService
{
    // The source type column holds 40 characters, so a sales source type carries at most three ".reversal" suffixes; the chain
    // can never be longer, and this bound only guards the loop.
    internal const int MaxReversalChain = 8;

    /// <summary>How many documents without an entry the list names; the total counts them all.</summary>
    internal const int UnpostedListed = 200;

    public bool TrialBalanceIsSmall => journalSums.FromDays;

    public async Task<Result<IReadOnlyList<AccountView>>> ListAccountsAsync(CancellationToken cancellationToken)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .OrderBy(account => account.Code)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<AccountView>>([.. accounts.Select(View)]);
    }

    public async Task<Result<AccountView>> CreateAccountAsync(AccountInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<AccountView>(NoTenant());
        }

        if (Invalid(input.Code, input.Name, input.Type) is { } invalid)
        {
            return Result.Failure<AccountView>(invalid);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockChartAsync(tenantId, cancellationToken);

        if (await db.Accounts.AnyAsync(account => account.Code == input.Code, cancellationToken))
        {
            return Result.Failure<AccountView>(new Error("ledger.code_taken", $"An account with the code '{input.Code}' already exists."));
        }

        // A parent is an account of this company's chart. The chart import adds its accounts directly, not through this method.
        if (input.ParentCode is { } parentCode
            && !await db.Accounts.AnyAsync(account => account.Code == parentCode, cancellationToken))
        {
            return Result.Failure<AccountView>(new Error(
                "ledger.account_invalid",
                $"No account has the code '{parentCode}' to be the parent.",
                Field("/parentCode")));
        }

        var account = Account.Create(tenantId, input.Code, input.Name, input.Type, input.ParentCode, isActive: true);
        db.Accounts.Add(account);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (Violates(exception, "ux_accounts_tenant_code"))
        {
            // A concurrent create of the same code won between the check above and this insert.
            db.ChangeTracker.Clear();
            return Result.Failure<AccountView>(new Error("ledger.code_taken", $"An account with the code '{input.Code}' already exists."));
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(View(account));
    }

    public async Task<Result<AccountView>> UpdateAccountAsync(string code, AccountUpdate input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<AccountView>(NoTenant());
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockChartAsync(tenantId, cancellationToken);

        var account = await db.Accounts.FirstOrDefaultAsync(entity => entity.Code == code, cancellationToken);
        if (account is null)
        {
            return Result.Failure<AccountView>(UnknownAccount(code));
        }

        if (Invalid(code, input.Name, account.Type) is { } invalid)
        {
            return Result.Failure<AccountView>(invalid);
        }

        account.Rename(input.Name);
        account.Activate(input.IsActive);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(View(account));
    }

    public async Task<Result<IReadOnlyList<RoleView>>> ListRolesAsync(CancellationToken cancellationToken)
    {
        var roles = await db.AccountRoles.AsNoTracking()
            .OrderBy(role => role.Role)
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<RoleView>>([.. roles.Select(role => new RoleView(role.Role, role.AccountCode))]);
    }

    public async Task<Result<RoleView>> SetRoleAsync(string role, string accountCode, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<RoleView>(NoTenant());
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.LockChartAsync(tenantId, cancellationToken);

        if (!await db.Accounts.AnyAsync(account => account.Code == accountCode && account.IsActive, cancellationToken))
        {
            return Result.Failure<RoleView>(AccountRefusals.Unknown(
                accountCode,
                $"Account '{accountCode}' is not an active account of this company."));
        }

        var mapped = await db.AccountRoles.FirstOrDefaultAsync(entity => entity.Role == role, cancellationToken);
        if (mapped is null)
        {
            mapped = AccountRole.Create(tenantId, role, accountCode);
            db.AccountRoles.Add(mapped);
        }
        else
        {
            mapped.MapTo(accountCode);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (Violates(exception, "ux_account_roles_tenant_role"))
        {
            // A concurrent first mapping of the same role won; the caller retries and updates that mapping.
            db.ChangeTracker.Clear();
            return Result.Failure<RoleView>(new Error(
                "ledger.write_contended",
                $"The role '{role}' was mapped by another request at the same time. Try again."));
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(new RoleView(mapped.Role, mapped.AccountCode));
    }

    public async Task<Result<TrialBalanceView>> TrialBalanceAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var currency = await CurrencyAsync(cancellationToken);
        // With no start nothing is before the period, so every opening balance is zero.
        var start = from ?? DateOnly.MinValue;

        // One grouped statement, so every figure is of the same journal. The closing balance is summed on its own, not worked out as
        // opening plus turnover: the screen checks the one against the other, and the check has to be able to fail.
        var rows = journalSums.Dated();
        if (to is { } end)
        {
            rows = rows.Where(row => row.Date <= end);
        }

        var sums = await rows
            .GroupBy(row => row.AccountCode)
            .Select(group => new
            {
                Code = group.Key,
                Opening = group.Sum(row => row.Date < start ? row.Debit - row.Credit : 0m),
                Debit = group.Sum(row => row.Date >= start ? row.Debit : 0m),
                Credit = group.Sum(row => row.Date >= start ? row.Credit : 0m),
                Closing = group.Sum(row => row.Debit - row.Credit),
                InPeriod = group.Sum(row => row.Date >= start ? row.Lines : 0L),
            })
            .ToListAsync(cancellationToken);

        var names = await NamesAsync(cancellationToken);
        var perAccount = sums
            // An account with no line in the period stays listed while it carries a balance.
            .Where(sum => sum.InPeriod > 0 || sum.Opening != 0m || sum.Closing != 0m)
            .Select(sum => new TrialBalanceRow(
                sum.Code,
                names.GetValueOrDefault(sum.Code, sum.Code),
                sum.Debit,
                sum.Credit,
                sum.Debit - sum.Credit,
                sum.Opening,
                sum.Closing))
            .OrderBy(row => row.Code, StringComparer.Ordinal)
            .ToList();

        var unresolved = await UnresolvedFailuresAsync(cancellationToken);

        return Result.Success(new TrialBalanceView(
            perAccount,
            perAccount.Sum(row => row.Debit),
            perAccount.Sum(row => row.Credit),
            perAccount.Sum(row => Math.Max(row.OpeningBalance, 0m)),
            perAccount.Sum(row => Math.Max(-row.OpeningBalance, 0m)),
            perAccount.Sum(row => Math.Max(row.ClosingBalance, 0m)),
            perAccount.Sum(row => Math.Max(-row.ClosingBalance, 0m)),
            unresolved,
            currency.Code));
    }

    public async Task<Result<AccountCardView>> AccountCardAsync(
        string code,
        DateOnly? from,
        DateOnly? to,
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        var account = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(entity => entity.Code == code, cancellationToken);
        if (account is null)
        {
            return Result.Failure<AccountCardView>(UnknownAccount(code));
        }

        var currency = await CurrencyAsync(cancellationToken);
        var take = Math.Clamp(limit, 1, 500);
        var start = from ?? DateOnly.MinValue;
        var all = JournalLines(to).Where(row => row.Line.AccountCode == code);
        var period = all
            .Where(row => row.Entry.Date >= start)
            .OrderBy(row => row.Entry.Date)
            .ThenBy(row => row.Line.EntryId)
            .ThenBy(row => row.Line.LineNo);

        // The totals and the page are several statements; one snapshot keeps a posting made between them out of all of them.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var totals = await all
            .GroupBy(row => row.Line.AccountCode)
            .Select(group => new
            {
                Opening = group.Sum(row => row.Entry.Date < start ? row.Line.Debit - row.Line.Credit : 0m),
                Debit = group.Sum(row => row.Entry.Date >= start ? row.Line.Debit : 0m),
                Credit = group.Sum(row => row.Entry.Date >= start ? row.Line.Credit : 0m),
                Closing = group.Sum(row => row.Line.Debit - row.Line.Credit),
                Lines = group.Count(row => row.Entry.Date >= start),
            })
            .SingleOrDefaultAsync(cancellationToken);
        var opening = totals?.Opening ?? 0m;

        // A later page starts where the lines before it left the balance.
        var balance = opening;
        if (offset > 0)
        {
            balance += await period.Take(offset).SumAsync(row => row.Line.Debit - row.Line.Credit, cancellationToken);
        }

        var rows = await period
            .Skip(offset)
            .Take(take)
            .Select(row => new
            {
                EntryId = row.Line.EntryId.Value,
                row.Entry.Date,
                row.Entry.Description,
                row.Line.Debit,
                row.Line.Credit,
            })
            .ToListAsync(cancellationToken);
        var unresolved = await UnresolvedFailuresAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var card = new List<CardRow>(rows.Count);
        foreach (var row in rows)
        {
            balance += row.Debit - row.Credit;
            card.Add(new CardRow(row.EntryId, row.Date, row.Description, row.Debit, row.Credit, balance));
        }

        return Result.Success(new AccountCardView(
            account.Code,
            account.Name,
            card,
            opening,
            totals?.Debit ?? 0m,
            totals?.Credit ?? 0m,
            totals?.Closing ?? 0m,
            totals?.Lines ?? 0,
            offset,
            unresolved,
            currency.Code));
    }

    public async Task<Result<EntryView>> EntryAsync(Guid id, CancellationToken cancellationToken)
    {
        var entry = await db.JournalEntries.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == new JournalEntryId(id), cancellationToken);
        return entry is null
            ? Result.Failure<EntryView>(EntryNotFound(id))
            : Result.Success(await ViewAsync(entry, cancellationToken));
    }

    public async Task<Result<IReadOnlyList<EntryView>>> EntriesForSourceAsync(
        string sourceType,
        Guid sourceId,
        CancellationToken cancellationToken)
    {
        // A reversal names the entry it reverses as its source, with ".reversal" added to the source type; a reversal can itself be
        // reversed, so the chain is followed link by link, each one a lookup on the unique (tenant, source type, source id) index.
        var entries = new List<EntryView>();
        var type = sourceType;
        var source = sourceId;
        for (var link = 0; link < MaxReversalChain; link++)
        {
            var currentType = type;
            var currentSource = source;
            var entry = await db.JournalEntries.AsNoTracking()
                .FirstOrDefaultAsync(entity => entity.SourceType == currentType && entity.SourceEventId == currentSource, cancellationToken);
            if (entry is null)
            {
                break;
            }

            entries.Add(await ViewAsync(entry, cancellationToken));
            type = $"{currentType}.reversal";
            source = entry.Id.Value;
        }

        return Result.Success<IReadOnlyList<EntryView>>(entries);
    }

    public async Task<Result<EntryView>> ReverseAsync(Guid id, DateOnly date, CancellationToken cancellationToken)
    {
        var entry = await db.JournalEntries.FirstOrDefaultAsync(entity => entity.Id == new JournalEntryId(id), cancellationToken);
        if (entry is null)
        {
            return Result.Failure<EntryView>(EntryNotFound(id));
        }

        if (entry.SourceType.StartsWith("payments.", StringComparison.Ordinal))
        {
            // Reversing the entry alone would leave the money counted on the invoice and gone from the cash account.
            return Result.Failure<EntryView>(new Error(
                "ledger.reverse_payment_instead",
                "This entry belongs to a payment, a refund, an expense, a transfer, the owner's money, a supplier payment, opening money or an old debt. Undo it in the list it was recorded in."));
        }

        // Its document is cancelled instead: that takes the quantity back together with the value.
        if (entry.SourceType == PostingRules.InventoryOpening)
        {
            return Result.Failure<EntryView>(new Error(
                "ledger.opening_not_reversible",
                "An opening stock entry is not reversed on its own: the value would leave the journal while the quantity stays."));
        }

        // The same for every other stock movement, and a receipt's entry is what the company owes the supplier as well.
        if (entry.SourceType == PostingRules.InventoryMovement)
        {
            return Result.Failure<EntryView>(new Error(
                "ledger.stock_entry_not_reversible",
                "This entry comes from a stock document and cannot be reversed in the journal."));
        }

        if (await db.JournalEntries.AnyAsync(entity => entity.ReversesEntryId == entry.Id, cancellationToken))
        {
            return Result.Failure<EntryView>(new Error("ledger.already_reversed", "The entry is already reversed."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // As every posting does first: the day totals are shared rows.
        await db.LockChartAsync(entry.TenantId, cancellationToken);

        // Held until the reversal commits: a closing waits for it, or it sees the new date.
        var closing = await closingDate.LockAsync(transaction.GetDbTransaction(), cancellationToken);
        if (ClosedPeriod.Refusal(date, closing, "/date") is { } closed)
        {
            return Result.Failure<EntryView>(closed);
        }

        // Checked here and not in JournalEntry.Reverse: the undo of a document posts its own date, which its own rules allowed.
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        var today = CompanyTime.Today(clock.UtcNow, profile?.TimeZone ?? CompanyTime.Utc);
        if (ReversalDateRefusal(date, entry.Date, today) is { } refused)
        {
            return Result.Failure<EntryView>(refused);
        }

        var lines = await db.JournalLines.AsNoTracking()
            .Where(line => line.EntryId == entry.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);

        var domainLines = lines.Select(line => line.ToLine()).ToList();

        var language = ChartProvisioner.Language(profile?.CountryCode ?? string.Empty);
        var reversal = entry.Reverse(date, clock.UtcNow, PostingTexts.Reversal(language, entry.Description, entry.SourceEventId));
        try
        {
            await journal.WriteAsync([new JournalPart(reversal, [.. domainLines.Select(line => line.Mirror())])], cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (Violates(exception, "ux_journal_entries_source"))
        {
            // The reversal's source is the reversed entry, so a concurrent reversal of the same entry lands on this index.
            db.ChangeTracker.Clear();
            return Result.Failure<EntryView>(new Error("ledger.already_reversed", "The entry is already reversed."));
        }

        return Result.Success(await ViewAsync(reversal, cancellationToken));
    }

    // The same window as the undo of a payment: between the two dates the trial balance would otherwise show the reversal of
    // something not yet booked.
    private static Error? ReversalDateRefusal(DateOnly date, DateOnly entryDate, DateOnly today)
    {
        if (date < entryDate)
        {
            return new Error("ledger.reverse_date_early", "The date cannot be before the date of the entry.");
        }

        var latest = entryDate > today ? entryDate : today;
        return date > latest ? new Error("ledger.reverse_date_future", "The date is too late.") : null;
    }

    public async Task<Result<IReadOnlyList<PostingFailureView>>> ListFailuresAsync(
        bool unresolvedOnly,
        CancellationToken cancellationToken)
    {
        var query = db.PostingFailures.AsNoTracking();
        if (unresolvedOnly)
        {
            query = query.Where(failure => failure.ResolvedAt == null);
        }

        var failures = await query.OrderBy(failure => failure.OccurredAt).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<PostingFailureView>>([.. failures.Select(View)]);
    }

    public async Task<Result<UnpostedView>> ListUnpostedAsync(CancellationToken cancellationToken)
    {
        var missing = await unposted.FindAsync(from: null, clock.UtcNow - JournalDelay.Warning, cancellationToken);
        var refused = await unposted.RefusedAsync(cancellationToken);
        var documents = missing.Where(document => !refused.Contains(document.SourceId)).OrderBy(document => document.RecordedAt).ToList();
        return Result.Success(new UnpostedView(
            documents.Count,
            [.. documents.Take(UnpostedListed).Select(document => new UnpostedDocumentView(
                document.SourceType,
                document.SourceId,
                document.Number,
                document.RecordedAt))]));
    }

    public async Task<Result<PostingFailureView>> RetryAsync(Guid failureId, CancellationToken cancellationToken)
    {
        var failure = await db.PostingFailures
            .FirstOrDefaultAsync(entity => entity.Id == new PostingFailureId(failureId), cancellationToken);
        if (failure is null)
        {
            return Result.Failure<PostingFailureView>(new Error(
                "ledger.posting_failure_not_found",
                $"No posting failure has the id {failureId}."));
        }

        // A row stored before 0.1.7 may hold no currency (GH #1140). Every event's money is in the company's base currency, which
        // is set once at sign-up, so that is the missing one.
        if (await profiles.GetCurrentAsync(cancellationToken) is not { BaseCurrency: var currency })
        {
            return Result.Failure<PostingFailureView>(NoTenant());
        }

        // The retry posts exactly what the handler would have: the same source type and the same builder, from the stored payload.
        var posted = failure.SourceType switch
        {
            PostingRules.SalesInvoice => await RetrySalesInvoiceAsync(failure.Payload, currency, cancellationToken),
            PostingRules.SalesCreditNote => await RetryCreditNoteAsync(failure.Payload, currency, cancellationToken),
            PostingRules.InventoryMovement or PostingRules.InventoryOpening => await RetryStockAsync(failure.Payload, currency, cancellationToken),
            PostingRules.Payment => await RetryPaymentAsync(failure.Payload, currency, cancellationToken),
            PostingRules.Refund => await RetryRefundAsync(failure.Payload, currency, cancellationToken),
            PostingRules.PaymentReversal => await RetryPaymentReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.RefundReversal => await RetryRefundReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.Expense => await RetryExpenseAsync(failure.Payload, currency, cancellationToken),
            PostingRules.ExpenseReversal => await RetryExpenseReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.Opening => await RetryOpeningAsync(failure.Payload, currency, cancellationToken),
            PostingRules.OpeningReversal => await RetryOpeningReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.Transfer => await RetryTransferAsync(failure.Payload, currency, cancellationToken),
            PostingRules.TransferReversal => await RetryTransferReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.OwnerMoney => await RetryOwnerMoneyAsync(failure.Payload, currency, cancellationToken),
            PostingRules.OwnerMoneyReversal => await RetryOwnerMoneyReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.SupplierPayment => await RetrySupplierPaymentAsync(failure.Payload, currency, cancellationToken),
            PostingRules.SupplierPaymentReversal => await RetrySupplierPaymentReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.Advance => await RetryAdvanceAsync(failure.Payload, currency, cancellationToken),
            PostingRules.AdvanceRefund => await RetryAdvanceRefundAsync(failure.Payload, currency, cancellationToken),
            PostingRules.AdvanceReversal => await RetryAdvanceReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.AdvanceApplication => await RetryAdvanceApplicationAsync(failure.Payload, currency, cancellationToken),
            PostingRules.AdvanceUnapply => await RetryAdvanceUnapplyAsync(failure.Payload, currency, cancellationToken),
            PostingRules.OpeningReceivable => await RetryOpeningDebtAsync(failure.Payload, currency, cancellationToken),
            PostingRules.OpeningReceivableReversal => await RetryOpeningDebtReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.OpeningAdvance => await RetryOpeningAdvanceAsync(failure.Payload, currency, cancellationToken),
            PostingRules.OpeningAdvanceReversal => await RetryOpeningAdvanceReversalAsync(failure.Payload, currency, cancellationToken),
            PostingRules.OpeningPayable => await RetrySupplierOpeningDebtAsync(failure.Payload, currency, cancellationToken),
            PostingRules.OpeningPayableReversal => await RetrySupplierOpeningDebtReversalAsync(failure.Payload, currency, cancellationToken),
            _ => Result.Failure(new Error("ledger.source_unknown", $"No retry exists for '{failure.SourceType}'.")),
        };

        if (posted.IsFailure)
        {
            failure.Rewrite(posted.Error!.Code, posted.Error.Message);
            await db.SaveChangesAsync(cancellationToken);
            return Result.Failure<PostingFailureView>(posted.Error);
        }

        failure.Resolve(clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success(View(failure));
    }

    public async Task<Result<RetryAllView>> RetryAllAsync(CancellationToken cancellationToken)
    {
        if (tenant.Current is null)
        {
            return Result.Failure<RetryAllView>(NoTenant());
        }

        var open = await db.PostingFailures.AsNoTracking()
            .Where(failure => failure.ResolvedAt == null)
            .OrderBy(failure => failure.OccurredAt)
            .ThenBy(failure => failure.Id)
            .Select(failure => failure.Id)
            .ToListAsync(cancellationToken);

        // An undo can be recorded before what it takes back. It is tried again as long as a pass has booked something it may wait for.
        var posted = 0;
        var next = open;
        while (next.Count > 0)
        {
            var waiting = new List<PostingFailureId>();
            var before = posted;
            foreach (var id in next)
            {
                switch (await RetryApartAsync(id, cancellationToken))
                {
                    case RetryOutcome.Posted:
                        posted++;
                        break;
                    case RetryOutcome.WaitsForOriginal:
                        waiting.Add(id);
                        break;
                }
            }

            next = posted > before ? waiting : [];
        }

        return Result.Success(new RetryAllView(open.Count, posted, open.Count - posted));
    }

    /// <summary>
    /// One retry in a scope of its own, as if it were a request of its own: what a failed one leaves tracked cannot reach the next. An
    /// error in one row (a payload that cannot be read) is logged and counts as failed. A lost database ends the run: every other row
    /// would fail the same way, and what is booked stays booked.
    /// </summary>
    private async Task<RetryOutcome> RetryApartAsync(PostingFailureId id, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        context.Current = tenant.Current;
        context.UserId = tenant.UserId;
        try
        {
            var retried = await scope.ServiceProvider.GetRequiredService<ILedgerService>().RetryAsync(id.Value, cancellationToken);
            return retried.IsSuccess
                ? RetryOutcome.Posted
                : retried.Error!.Code is "ledger.original_not_booked" or "ledger.original_entry_missing"
                    ? RetryOutcome.WaitsForOriginal
                    : RetryOutcome.Failed;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested && !IsDatabaseLost(exception))
        {
            LogRetryFailed(logger, id.Value, exception);
            return RetryOutcome.Failed;
        }
    }

    /// <summary>
    /// The connection failed, not a statement: a <see cref="PostgresException"/> is the server's answer to one row. A command that got
    /// no answer in time counts as lost too, so one row that times out ends the run.
    /// </summary>
    internal static bool IsDatabaseLost(Exception exception)
    {
        for (var cause = exception; cause is not null; cause = cause.InnerException)
        {
            if (cause is NpgsqlException)
            {
                return cause is not PostgresException;
            }
        }

        return false;
    }

    private enum RetryOutcome
    {
        Posted,
        Failed,
        WaitsForOriginal,
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Retrying the posting failure {FailureId} ended in an error; it stays open")]
    private static partial void LogRetryFailed(ILogger logger, Guid failureId, Exception exception);

    private async Task<Result> RetrySalesInvoiceAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<SalesInvoicePosted>(payload, currency)
            ?? throw new InvalidOperationException("A stored sales invoice payload is not readable.");
        return await posting.PostAsync(message, PostingRules.SalesInvoice, message.InvoiceId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryCreditNoteAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<SalesCreditNotePosted>(payload, currency)
            ?? throw new InvalidOperationException("A stored credit note payload is not readable.");
        return await posting.PostAsync(message, PostingRules.SalesCreditNote, message.CreditNoteId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryPaymentAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<PaymentRecorded>(payload, currency)
            ?? throw new InvalidOperationException("A stored payment payload is not readable.");
        return await posting.PostPaymentAsync(message, cancellationToken);
    }

    private async Task<Result> RetryRefundAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<PaymentRefunded>(payload, currency)
            ?? throw new InvalidOperationException("A stored refund payload is not readable.");
        return await posting.PostRefundAsync(message, cancellationToken);
    }

    private async Task<Result> RetryPaymentReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<PaymentReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored payment reversal payload is not readable.");
        return await posting.PostPaymentReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetryRefundReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<RefundReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored refund reversal payload is not readable.");
        return await posting.PostRefundReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetryExpenseAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<ExpenseRecorded>(payload, currency)
            ?? throw new InvalidOperationException("A stored expense payload is not readable.");
        return await posting.PostAsync(message, PostingRules.Expense, message.ExpenseId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryOpeningAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<OpeningMoneyRecorded>(payload, currency)
            ?? throw new InvalidOperationException("A stored opening money payload is not readable.");
        return await posting.PostAsync(message, PostingRules.Opening, message.OpeningId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryOpeningReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<OpeningMoneyReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored opening money reversal payload is not readable.");
        return await posting.PostOpeningReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetryExpenseReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<ExpenseReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored expense reversal payload is not readable.");
        return await posting.PostExpenseReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetryTransferAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<MoneyTransferred>(payload, currency)
            ?? throw new InvalidOperationException("A stored transfer payload is not readable.");
        return await posting.PostAsync(message, PostingRules.Transfer, message.TransferId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryTransferReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<MoneyTransferReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored transfer reversal payload is not readable.");
        return await posting.PostTransferReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetryOwnerMoneyAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<OwnerMoneyRecorded>(payload, currency)
            ?? throw new InvalidOperationException("A stored owner's money payload is not readable.");
        return await posting.PostAsync(message, PostingRules.OwnerMoney, message.OwnerMoneyId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryOwnerMoneyReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<OwnerMoneyReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored owner's money reversal payload is not readable.");
        return await posting.PostOwnerMoneyReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetryAdvanceAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<AdvanceReceived>(payload, currency)
            ?? throw new InvalidOperationException("A stored advance payload is not readable.");
        return await posting.PostAsync(message, PostingRules.Advance, message.AdvanceId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryAdvanceRefundAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<AdvanceRefunded>(payload, currency)
            ?? throw new InvalidOperationException("A stored advance refund payload is not readable.");
        return await posting.PostAsync(message, PostingRules.AdvanceRefund, message.RefundId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryAdvanceReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<AdvanceReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored advance reversal payload is not readable.");
        return await posting.PostAdvanceReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetryAdvanceApplicationAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<AdvanceApplied>(payload, currency)
            ?? throw new InvalidOperationException("A stored advance application payload is not readable.");
        return await posting.PostAdvanceApplicationAsync(message, cancellationToken);
    }

    private async Task<Result> RetryAdvanceUnapplyAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<AdvanceApplicationReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored advance take-back payload is not readable.");
        return await posting.PostAdvanceUnapplyAsync(message, cancellationToken);
    }

    private async Task<Result> RetryOpeningDebtAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<CustomerOpeningDebtRecorded>(payload, currency)
            ?? throw new InvalidOperationException("A stored old debt payload is not readable.");
        return await posting.PostAsync(message, PostingRules.OpeningReceivable, message.DebtId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryOpeningDebtReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<CustomerOpeningDebtReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored old debt reversal payload is not readable.");
        return await posting.PostOpeningDebtReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetryOpeningAdvanceAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<CustomerOpeningAdvanceRecorded>(payload, currency)
            ?? throw new InvalidOperationException("A stored old advance payload is not readable.");
        return await posting.PostAsync(message, PostingRules.OpeningAdvance, message.AdvanceId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetryOpeningAdvanceReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<CustomerOpeningAdvanceReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored old advance reversal payload is not readable.");
        return await posting.PostOpeningAdvanceReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetrySupplierPaymentAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<SupplierPaid>(payload, currency)
            ?? throw new InvalidOperationException("A stored supplier payment payload is not readable.");
        return await posting.PostAsync(message, PostingRules.SupplierPayment, message.PaymentId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetrySupplierPaymentReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<SupplierPaymentReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored supplier payment reversal payload is not readable.");
        return await posting.PostSupplierPaymentReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetrySupplierOpeningDebtAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<SupplierOpeningDebtRecorded>(payload, currency)
            ?? throw new InvalidOperationException("A stored supplier opening debt payload is not readable.");
        return await posting.PostAsync(message, PostingRules.OpeningPayable, message.DebtId, PostingRules.For, cancellationToken);
    }

    private async Task<Result> RetrySupplierOpeningDebtReversalAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<SupplierOpeningDebtReversed>(payload, currency)
            ?? throw new InvalidOperationException("A stored supplier opening debt reversal payload is not readable.");
        return await posting.PostSupplierOpeningDebtReversalAsync(message, cancellationToken);
    }

    private async Task<Result> RetryStockAsync(string payload, Currency currency, CancellationToken cancellationToken)
    {
        var message = LedgerPayload.Deserialize<StockMoved>(payload, currency)
            ?? throw new InvalidOperationException("A stored stock movement payload is not readable.");
        return await posting.PostAsync(message, PostingRules.SourceTypeOf(message.Kind), message.MovementId, PostingRules.For, cancellationToken);
    }

    /// <summary>Every journal line up to a date, with its entry. Filtering and ordering stay on the two joined rows.</summary>
    private IQueryable<PostedLine> JournalLines(DateOnly? to)
    {
        var entries = db.JournalEntries.AsNoTracking();
        if (to is { } end)
        {
            entries = entries.Where(entry => entry.Date <= end);
        }

        return
            from line in db.JournalLines.AsNoTracking()
            join entry in entries on line.EntryId equals entry.Id
            select new PostedLine { Line = line, Entry = entry };
    }

    private Task<int> UnresolvedFailuresAsync(CancellationToken cancellationToken) =>
        db.PostingFailures.CountAsync(failure => failure.ResolvedAt == null, cancellationToken);

    private async Task<Dictionary<string, string>> NamesAsync(CancellationToken cancellationToken) =>
        await db.Accounts.AsNoTracking().ToDictionaryAsync(account => account.Code, account => account.Name, cancellationToken);

    private async Task<EntryView> ViewAsync(JournalEntry entry, CancellationToken cancellationToken)
    {
        var names = await NamesAsync(cancellationToken);
        var lines = await db.JournalLines.AsNoTracking()
            .Where(line => line.EntryId == entry.Id)
            .OrderBy(line => line.LineNo)
            .ToListAsync(cancellationToken);

        var currency = lines.Count > 0 ? lines[0].Currency : (await CurrencyAsync(cancellationToken)).Code;
        return new EntryView(
            entry.Id.Value,
            entry.Date,
            entry.Description,
            entry.SourceType,
            entry.SourceEventId,
            entry.ReversesEntryId?.Value,
            [.. lines.Select(line => new EntryLineView(
                line.LineNo,
                line.AccountCode,
                names.GetValueOrDefault(line.AccountCode, line.AccountCode),
                line.Debit,
                line.Credit))],
            lines.Sum(line => line.Debit),
            lines.Sum(line => line.Credit),
            currency);
    }

    private async Task<Currency> CurrencyAsync(CancellationToken cancellationToken)
    {
        var profile = await profiles.GetCurrentAsync(cancellationToken);
        return profile?.BaseCurrency ?? new Currency("PLN");
    }

    private static Error? Invalid(string code, string name, string type)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 20)
        {
            return new Error("ledger.account_invalid", "An account code is 1 to 20 characters.", Field("/code"));
        }

        if (string.IsNullOrWhiteSpace(name) || name.Length > 200)
        {
            return new Error("ledger.account_invalid", "An account name is 1 to 200 characters.", Field("/name"));
        }

        return AccountTypes.All.Contains(type, StringComparer.Ordinal)
            ? null
            : new Error("ledger.account_invalid", "An account type is asset, liability, equity, revenue or expense.", Field("/type"));
    }

    private static Dictionary<string, IReadOnlyList<string>> Field(string field, string? message = null) =>
        new() { [field] = [message ?? "Invalid value."] };

    private static AccountView View(Account account) =>
        new(account.Id.Value, account.Code, account.Name, account.Type, account.ParentCode, account.IsActive);

    private static PostingFailureView View(PostingFailure failure) =>
        new(
            failure.Id.Value,
            failure.SourceType,
            failure.SourceEventId,
            failure.ErrorCode,
            failure.ErrorMessage,
            failure.OccurredAt,
            failure.ResolvedAt);

    private static Error NoTenant() => new("ledger.tenant_required", "The ledger works inside a company.");

    private static Error UnknownAccount(string code) => AccountRefusals.Unknown(code, $"No account has the code '{code}'.");

    private static Error EntryNotFound(Guid id) => new("ledger.entry_not_found", $"No journal entry has the id {id}.");

    private sealed class PostedLine
    {
        public required JournalLineRow Line { get; init; }

        public required JournalEntry Entry { get; init; }
    }

    private static bool Violates(DbUpdateException exception, string index) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } violation
        && violation.ConstraintName == index;
}
