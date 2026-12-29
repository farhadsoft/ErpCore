using ErpCore.Infrastructure.Authorization;
using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// A member limited to shops pays out of a till no more cash than the program says is in it (decision 193). Whoever may undo payments
/// (<see cref="PaymentsPermissions.Reverse"/>: the administrator and the accountant) is not stopped. Every command that takes cash out of
/// a till asks here, on its own transaction and before it takes a number.
/// </summary>
internal sealed class TillCover(
    PaymentsDbContext db,
    TillReader tills,
    IDataScope dataScope,
    ITenantAccessResolver access,
    TenantContext caller)
{
    public const string Code = "payments.till_not_enough";

    /// <summary>Null when the money may leave. A method without a till, and cash of no shop, are not asked about.</summary>
    public async Task<Error?> RefusalAsync(
        string method,
        Guid? till,
        decimal amount,
        string currency,
        CancellationToken cancellationToken)
    {
        if (!PaymentMethods.HasTill(method) || method != PaymentMethods.Cash || till is not { } shop)
        {
            return null;
        }

        // Everyone who takes money out waits here, limited or not, until the transaction before has committed: the sum below is then
        // read with its row, so two commands cannot both be paid from the same money. Taken after the document's own locks and before
        // the number series, by every caller.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtext({"payments.till:" + shop}))", cancellationToken);

        if (!(await dataScope.GetAsync(cancellationToken)).IsRestricted
            || await AuthorizationSetup.HasPermissionAsync(access, caller, PaymentsPermissions.Reverse, cancellationToken))
        {
            return null;
        }

        var sums = await db.CashRows()
            .Where(row => row.WarehouseId == shop)
            .GroupBy(row => row.Kind)
            .Select(group => new { Kind = group.Key, Amount = group.Sum(row => row.Amount) })
            .ToListAsync(cancellationToken);
        var held = sums.Sum(sum => TillMoves.Sign(sum.Kind) * sum.Amount);
        if (amount <= held)
        {
            return null;
        }

        var name = await tills.NameAsync(shop, cancellationToken);
        var extensions = new Dictionary<string, object?>
        {
            ["shopName"] = name,
            ["amount"] = DecimalText.Amount(amount),
            ["currency"] = currency,
        };
        var message = $"The till of {name} does not hold {DecimalText.Amount(amount)} {currency}.";

        // What is in the till is told only to whoever may read payments.
        if (await AuthorizationSetup.HasPermissionAsync(access, caller, PaymentsPermissions.Read, cancellationToken))
        {
            var available = DecimalText.Amount(Math.Max(held, 0m));
            extensions["available"] = available;
            message = $"The till of {name} holds {available} {currency}, so {DecimalText.Amount(amount)} {currency} cannot be paid out of it.";
        }

        message += " Enter a smaller amount, or ask the accountant.";
        return new Error(Code, message, new Dictionary<string, IReadOnlyList<string>> { ["/amount"] = [message] }, extensions);
    }
}
