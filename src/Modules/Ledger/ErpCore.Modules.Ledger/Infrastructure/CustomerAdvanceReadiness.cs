using ErpCore.Modules.Identity.Contracts;
using ErpCore.Modules.Ledger.Application;
using ErpCore.Modules.Ledger.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Ledger.Infrastructure;

/// <summary>
/// The chart as an advance entry needs it: an active account for <c>customer_advances</c>, mapped by the company or one
/// <see cref="ChartProvisioner"/> will add with the entry. What it will add is asked of the provisioner itself, so the two cannot differ.
/// </summary>
internal sealed class CustomerAdvanceReadiness(
    LedgerDbContext db,
    ITenantProfileQuery profiles,
    ChartProvisioner charts) : ICustomerAdvanceReadiness
{
    public async Task<Result> CheckAsync(CancellationToken cancellationToken)
    {
        if (await profiles.GetCurrentAsync(cancellationToken) is not { } profile)
        {
            return Result.Failure(new Error("ledger.tenant_required", "The ledger posts inside a company."));
        }

        // A first posting can commit between two of the reads. Entries are never removed, so a refusal reached without one is checked
        // again when one has appeared.
        var posted = await db.JournalEntries.AnyAsync(cancellationToken);
        var result = await CheckChartAsync(profile.CountryCode, posted, cancellationToken);
        return result.IsFailure && !posted && await db.JournalEntries.AnyAsync(cancellationToken)
            ? await CheckChartAsync(profile.CountryCode, posted: true, cancellationToken)
            : result;
    }

    private async Task<Result> CheckChartAsync(string countryCode, bool posted, CancellationToken cancellationToken)
    {
        const string Role = PostingRules.CustomerAdvances;
        var mapped = await db.AccountRoles.AsNoTracking()
            .Where(role => role.Role == Role)
            .Select(role => role.AccountCode)
            .FirstOrDefaultAsync(cancellationToken);
        if (mapped is null)
        {
            var plan = posted
                ? Result.Success(await charts.PlanTopUpAsync(countryCode, [Role], cancellationToken))
                : await charts.PlanMergeAsync(countryCode, cancellationToken);
            if (plan.IsFailure)
            {
                return Result.Failure(plan.Error!);
            }

            var planned = plan.Value.Roles.Where(role => role.Role == Role).Select(role => role.Code).FirstOrDefault();
            if (planned is null)
            {
                return Result.Failure(new Error(
                    "ledger.role_unmapped",
                    $"The chart of accounts maps no account to the role '{Role}'. Map one, then record the advance."));
            }

            if (plan.Value.Accounts.Any(account => account.Code == planned))
            {
                return Result.Success();
            }

            mapped = planned;
        }

        return await db.Accounts.AnyAsync(account => account.Code == mapped && account.IsActive, cancellationToken)
            ? Result.Success()
            : Result.Failure(new Error(
                "ledger.account_unknown",
                $"The role '{Role}' maps to account '{mapped}', which is not an active account of this company."));
    }
}
