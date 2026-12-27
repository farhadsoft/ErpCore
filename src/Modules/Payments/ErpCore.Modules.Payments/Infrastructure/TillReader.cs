using ErpCore.Infrastructure.Authorization;
using ErpCore.Modules.Inventory.Contracts;
using ErpCore.Modules.Payments.Contracts;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Payments.Infrastructure;

/// <summary>
/// The one place that knows what a till is. Today every active warehouse has one, so a till is named by its warehouse; when tills get a
/// list of their own, only this class changes. <see cref="ResolveAsync"/> does not ask whether
/// the member may use the till: the caller does.
/// </summary>
internal sealed class TillReader(IWarehouseQuery warehouses, IDataScope dataScope)
{
    private static readonly Error Invalid = new(
        "payments.till_invalid",
        "The till is an active warehouse of this company, and money that moves by bank names none.");

    private static readonly Error Required = new(
        "payments.till_required",
        "Name the till: the company has several.");

    internal static readonly Error OwnUnknown = new(
        "payments.own_shop_unknown",
        "The program does not know your shop. An administrator limits you to it under the company's members.");

    /// <summary>
    /// The tills that are the member's own: those of the shops the member is limited to, or the only one of the company. A member who is
    /// not limited in a company with several has none, because nothing says which it is.
    /// </summary>
    public async Task<List<Guid>> ListOwnAsync(CancellationToken cancellationToken)
    {
        var active = await warehouses.ListActiveIdsAsync(cancellationToken);
        var scope = await dataScope.GetAsync(cancellationToken);
        return scope.IsRestricted ? [.. active.Where(scope.Allows)]
            : active.Count == 1 ? [active[0]]
            : [];
    }

    /// <summary>The member's own till: the one the request names, else the only one.</summary>
    public async Task<Result<Guid?>> ResolveOwnAsync(Guid? named, CancellationToken cancellationToken)
    {
        var own = await ListOwnAsync(cancellationToken);
        if (own.Count == 0)
        {
            return Result.Failure<Guid?>(OwnUnknown);
        }

        if (named is { } wanted)
        {
            return own.Contains(wanted) ? Result.Success<Guid?>(wanted) : Result.Failure<Guid?>(PaymentsService.OutOfScope);
        }

        return own.Count == 1 ? Result.Success<Guid?>(own[0]) : Result.Failure<Guid?>(Required);
    }

    /// <summary>
    /// The till money of this method goes through: the one the request names; else the document's own shop, if it is active; else the
    /// company's only one; else the request has to say. The bank has no till: a request may not name one, and the document's shop is
    /// kept as it is. Null when there is none to name.
    /// </summary>
    public async Task<Result<Guid?>> ResolveAsync(string method, Guid? named, Guid? documentShop, CancellationToken cancellationToken)
    {
        if (!PaymentMethods.HasTill(method))
        {
            return named is null ? Result.Success(documentShop) : Result.Failure<Guid?>(Invalid);
        }

        var active = await warehouses.ListActiveIdsAsync(cancellationToken);
        if (named is { } till)
        {
            return active.Contains(till) ? Result.Success<Guid?>(till) : Result.Failure<Guid?>(Invalid);
        }

        if (documentShop is { } shop && active.Contains(shop))
        {
            return Result.Success<Guid?>(shop);
        }

        return active.Count switch
        {
            0 => Result.Success<Guid?>(null),
            1 => Result.Success<Guid?>(active[0]),
            _ => Result.Failure<Guid?>(Required),
        };
    }

    /// <summary>
    /// The till a transfer takes money from. Unlike everywhere else it may be a closed shop's, or the cash recorded without a shop: that
    /// is how what is left there gets out.
    /// </summary>
    public async Task<Result<Guid?>> ResolveSourceAsync(string method, Guid? named, bool noShop, CancellationToken cancellationToken)
    {
        if (noShop)
        {
            return named is null && PaymentMethods.HasTill(method) ? Result.Success<Guid?>(null) : Result.Failure<Guid?>(Invalid);
        }

        return named is { } till && PaymentMethods.HasTill(method)
            ? (await ListAsync([till], cancellationToken)).Any(shop => shop.Id == till) ? Result.Success<Guid?>(till) : Result.Failure<Guid?>(Invalid)
            : await ResolveAsync(method, named, documentShop: null, cancellationToken);
    }

    /// <summary>Every active till, and of <paramref name="others"/> the ones that are not active any more.</summary>
    public async Task<List<(Guid Id, string Name, bool Active)>> ListAsync(IReadOnlyCollection<Guid> others, CancellationToken cancellationToken)
    {
        var active = (await warehouses.ListActiveIdsAsync(cancellationToken)).ToHashSet();
        var names = await warehouses.GetNamesAsync([.. active.Union(others)], cancellationToken);
        return [.. names.Select(shop => (shop.Key, shop.Value, active.Contains(shop.Key)))];
    }

    /// <summary>The name a row keeps of the till.</summary>
    public async Task<string> NameAsync(Guid till, CancellationToken cancellationToken) =>
        (await warehouses.GetNamesAsync([till], cancellationToken))[till];
}
