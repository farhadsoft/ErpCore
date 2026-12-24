using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The chart as an opening stock entry needs it: an active account for <c>inventory</c>, and for <c>opening_balance</c> either an
/// active account the company mapped or a free template code for <see cref="ChartProvisioner"/> to create at the first opening.
/// Until the company has a journal entry, the chart is read as the first posting will leave it, with the template merged in.
/// </summary>
internal sealed class OpeningStockReadiness(
    LedgerDbContext db,
    ITenantProfileQuery profiles,
    ChartProvisioner charts) : IOpeningStockReadiness
{
    public async Task<Result> CheckAsync(CancellationToken cancellationToken)
    {
        // A first posting can commit between two of the reads and leave the check with half a chart. Entries are never removed,
        // so a refusal reached without one is checked again when one has appeared.
        var posted = await db.JournalEntries.AnyAsync(cancellationToken);
        var result = await CheckChartAsync(posted, cancellationToken);
        return result.IsFailure && !posted && await db.JournalEntries.AnyAsync(cancellationToken)
            ? await CheckChartAsync(posted: true, cancellationToken)
            : result;
    }

    private async Task<Result> CheckChartAsync(bool posted, CancellationToken cancellationToken)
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

            foreach (var (role, code) in plan.Value.Roles)
            {
                roles[role] = code;
            }
        }

        if (!roles.TryGetValue(ChartProvisioner.InventoryRole, out var stock))
        {
            return Unmapped(
                $"The chart of accounts maps no account to the role '{ChartProvisioner.InventoryRole}'. Map one, then enter the opening stock.");
        }

        if (!Active(accounts, stock))
        {
            return Inactive(stock);
        }

        if (roles.TryGetValue(ChartProvisioner.OpeningBalanceRole, out var counter))
        {
            return Active(accounts, counter) ? Result.Success() : Inactive(counter);
        }

        return accounts.ContainsKey(ChartProvisioner.OpeningBalanceCode)
            ? Unmapped(
                $"Account '{ChartProvisioner.OpeningBalanceCode}' is already used. Map an account to the role '{ChartProvisioner.OpeningBalanceRole}', then enter the opening stock.")
            : Result.Success();
    }

    private static bool Active(Dictionary<string, bool> accounts, string code) =>
        accounts.TryGetValue(code, out var active) && active;

    private static Result Unmapped(string message) => Result.Failure(new Error("ledger.role_unmapped", message));

    private static Result Inactive(string code) => Result.Failure(new Error(
        "ledger.account_unknown",
        $"A role maps to account '{code}', which is not an active account of this company."));
}
