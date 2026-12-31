using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The chart as an opening figure needs it: an active account for the role the figure is booked to (<c>inventory</c> for stock,
/// <c>receivables</c> for a customer's old debt, <c>grni</c> for a debt to a supplier), and for <c>opening_balance</c> either an active account the company mapped or a free
/// template code for <see cref="ChartProvisioner"/> to create at the first opening entry. Until the company has a journal entry, the
/// chart is read as the first posting will leave it, with the template merged in.
/// </summary>
internal sealed class OpeningBalanceReadiness(
    LedgerDbContext db,
    ITenantProfileQuery profiles,
    ChartProvisioner charts) : IOpeningStockReadiness, IOpeningDebtReadiness, ISupplierOpeningReadiness
{
    Task<Result> IOpeningStockReadiness.CheckAsync(CancellationToken cancellationToken) =>
        CheckAsync(ChartProvisioner.InventoryRole, "enter the opening stock", cancellationToken);

    Task<Result> IOpeningDebtReadiness.CheckAsync(CancellationToken cancellationToken) =>
        CheckAsync(PostingRules.Receivables, "enter the old debts", cancellationToken);

    async Task<Result> ISupplierOpeningReadiness.CheckAsync(CancellationToken cancellationToken)
    {
        const string then = "enter the debts to suppliers";
        var result = await CheckAsync(PostingRules.SupplierDebts, then, cancellationToken);
        if (result.IsFailure || await MappedAsync())
        {
            return result;
        }

        // Nothing is mapped yet, so the posting has to add the account, and not every country's template has it.
        var added = await profiles.GetCurrentAsync(cancellationToken) is { } profile
            ? await charts.PlanTopUpAsync(profile.CountryCode, [ChartProvisioner.OpeningBalanceRole], cancellationToken)
            : null;

        // Nothing to add also when the first posting has just mapped it, between the two reads.
        return added is { Roles.Count: > 0 } || await MappedAsync()
            ? result
            : Unmapped($"The chart of accounts maps no account to the role '{ChartProvisioner.OpeningBalanceRole}'. Map one, then {then}.");

        Task<bool> MappedAsync() =>
            db.AccountRoles.AnyAsync(role => role.Role == ChartProvisioner.OpeningBalanceRole, cancellationToken);
    }

    private async Task<Result> CheckAsync(string role, string then, CancellationToken cancellationToken)
    {
        // A first posting can commit between two of the reads and leave the check with half a chart. Entries are never removed,
        // so a refusal reached without one is checked again when one has appeared.
        var posted = await db.JournalEntries.AnyAsync(cancellationToken);
        var result = await CheckChartAsync(role, then, posted, cancellationToken);
        return result.IsFailure && !posted && await db.JournalEntries.AnyAsync(cancellationToken)
            ? await CheckChartAsync(role, then, posted: true, cancellationToken)
            : result;
    }

    private async Task<Result> CheckChartAsync(string role, string then, bool posted, CancellationToken cancellationToken)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .ToDictionaryAsync(account => account.Code, account => account.IsActive, StringComparer.Ordinal, cancellationToken);
        var roles = await db.AccountRoles.AsNoTracking()
            .ToDictionaryAsync(role => role.Role, role => role.AccountCode, StringComparer.Ordinal, cancellationToken);

        if (!posted)
        {
            if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
            {
                return Result.Failure(new Error("ledger.tenant_required", "The ledger posts inside a company."));
            }

            var plan = await charts.PlanMergeAsync(profile.CountryCode, cancellationToken);
            if (plan.IsFailure)
            {
                return Result.Failure(plan.Error!);
            }

            foreach (var account in plan.Value.Accounts)
            {
                accounts[account.Code] = true;
            }

            foreach (var (planned, code) in plan.Value.Roles)
            {
                roles[planned] = code;
            }
        }

        if (!roles.TryGetValue(role, out var figure))
        {
            return Unmapped($"The chart of accounts maps no account to the role '{role}'. Map one, then {then}.");
        }

        if (!Active(accounts, figure))
        {
            return Inactive(figure);
        }

        if (roles.TryGetValue(ChartProvisioner.OpeningBalanceRole, out var counter))
        {
            return Active(accounts, counter) ? Result.Success() : Inactive(counter);
        }

        return accounts.ContainsKey(ChartProvisioner.OpeningBalanceCode)
            ? Unmapped(
                $"Account '{ChartProvisioner.OpeningBalanceCode}' is already used. Map an account to the role '{ChartProvisioner.OpeningBalanceRole}', then {then}.")
            : Result.Success();
    }

    private static bool Active(Dictionary<string, bool> accounts, string code) =>
        accounts.TryGetValue(code, out var active) && active;

    private static Result Unmapped(string message) => Result.Failure(new Error("ledger.role_unmapped", message));

    private static Result Inactive(string code) => Result.Failure(AccountRefusals.Unknown(
        code,
        $"A role maps to account '{code}', which is not an active account of this company."));
}
