using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Catalog.Application;
using ErpCore.Modules.Catalog.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Catalog.Infrastructure;

/// <summary>
/// Writes the product tree. Each write takes the company's tree lock (a transaction-scoped advisory lock) before it reads the tree, so
/// the cycle and depth rules of <see cref="ProductGroupTree.Rules"/> hold also for two moves at the same time, and a delete cannot race an
/// assignment into the group it removes. Every id is read through the context, under row-level security: a foreign key check alone
/// would accept another company's group.
/// </summary>
internal sealed class ProductGroupService(CatalogDbContext db, ITenantContext tenant, IClock clock) : IProductGroupService
{
    /// <summary>Not the bare company id the Ledger locks, and not the VAT settings key, so tree edits wait on nothing else.</summary>
    internal const string LockPrefix = "catalog.groups:";

    /// <summary>The most products one assignment moves; a bigger selection is split by the client.</summary>
    internal const int MaxAssignment = 500;

    private static readonly Error NotFound = new("catalog.group_not_found", "No product group has that id.");

    private static readonly Error NotEmpty = new(
        "catalog.group_not_empty",
        "Only an empty group can be deleted: move its subgroups and products out first.");

    private static readonly Error Stale = new(
        "catalog.group_stale",
        "The group changed since it was loaded; reload and try again.");

    public async Task<Result<IReadOnlyList<ProductGroupView>>> ListAsync(CancellationToken cancellationToken)
    {
        var counts = await db.Products
            .Where(product => product.GroupId != null)
            .GroupBy(product => product.GroupId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key!.Value, row => row.Count, cancellationToken);
        var groups = await db.ProductGroups.AsNoTracking().OrderBy(group => group.Name).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<ProductGroupView>>(
            [.. groups.Select(group => View(group, counts.GetValueOrDefault(group.Id)))]);
    }

    public async Task<Result<ProductGroupView>> CreateAsync(ProductGroupInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<ProductGroupView>(new Error("catalog.tenant_required", "A product group is created inside a company."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tenantId, cancellationToken);
        var parents = await TreeAsync(cancellationToken);
        var parentId = input.ParentId is { } parent ? new ProductGroupId(parent) : (ProductGroupId?)null;
        if (parentId is { } wanted && !parents.ContainsKey(wanted.Value))
        {
            return Result.Failure<ProductGroupView>(ParentNotFound());
        }

        if (ProductGroupTree.Rules.CreateProblem(parents, parentId?.Value) is { } invalid)
        {
            return Result.Failure<ProductGroupView>(invalid);
        }

        var created = ProductGroup.Create(tenantId, parentId, input.Name ?? string.Empty, clock.UtcNow, tenant.UserId);
        if (created.IsFailure)
        {
            return Result.Failure<ProductGroupView>(created.Error!);
        }

        db.ProductGroups.Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(View(created.Value, 0));
    }

    public async Task<Result<ProductGroupView>> RenameAsync(Guid id, ProductGroupRename input, CancellationToken cancellationToken)
    {
        var group = await db.ProductGroups.FirstOrDefaultAsync(entity => entity.Id == new ProductGroupId(id), cancellationToken);
        if (group is null)
        {
            return Result.Failure<ProductGroupView>(NotFound);
        }

        if (group.Version != input.Version)
        {
            return Result.Failure<ProductGroupView>(Stale);
        }

        var renamed = group.Rename(input.Name ?? string.Empty, clock.UtcNow, tenant.UserId);
        if (renamed.IsFailure)
        {
            return Result.Failure<ProductGroupView>(renamed.Error!);
        }

        return await SaveAsync(group, cancellationToken);
    }

    public async Task<Result<ProductGroupView>> MoveAsync(Guid id, ProductGroupMove input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<ProductGroupView>(new Error("catalog.tenant_required", "A product group is moved inside a company."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tenantId, cancellationToken);
        var group = await db.ProductGroups.FirstOrDefaultAsync(entity => entity.Id == new ProductGroupId(id), cancellationToken);
        if (group is null)
        {
            return Result.Failure<ProductGroupView>(NotFound);
        }

        if (group.Version != input.Version)
        {
            return Result.Failure<ProductGroupView>(Stale);
        }

        var parents = await TreeAsync(cancellationToken);
        var parentId = input.ParentId is { } parent ? new ProductGroupId(parent) : (ProductGroupId?)null;
        if (parentId is { } wanted && !parents.ContainsKey(wanted.Value))
        {
            return Result.Failure<ProductGroupView>(ParentNotFound());
        }

        if (ProductGroupTree.Rules.MoveProblem(parents, group.Id.Value, parentId?.Value) is { } invalid)
        {
            return Result.Failure<ProductGroupView>(invalid);
        }

        if (group.ParentId != parentId)
        {
            group.MoveTo(parentId, clock.UtcNow, tenant.UserId);
        }

        var saved = await SaveAsync(group, cancellationToken);
        if (saved.IsSuccess)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return saved;
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure(new Error("catalog.tenant_required", "A product group is deleted inside a company."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tenantId, cancellationToken);
        var groupId = new ProductGroupId(id);
        var group = await db.ProductGroups.FirstOrDefaultAsync(entity => entity.Id == groupId, cancellationToken);
        if (group is null)
        {
            return Result.Failure(NotFound);
        }

        var hasChildren = await db.ProductGroups.AnyAsync(entity => entity.ParentId == groupId, cancellationToken);
        var hasProducts = await db.Products.AnyAsync(product => product.GroupId == groupId, cancellationToken);
        if (hasChildren || hasProducts)
        {
            return Result.Failure(NotEmpty);
        }

        db.ProductGroups.Remove(group);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            ProductGroupKeys.Violated(exception, ProductGroupKeys.ProductGroupForeignKey)
            || ProductGroupKeys.Violated(exception, ProductGroupKeys.ParentForeignKey))
        {
            // A product save does not take the tree lock, so a product can land in the group between the check above and the delete.
            db.ChangeTracker.Clear();
            return Result.Failure(NotEmpty);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<int>> AssignAsync(ProductGroupAssignment input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<int>(new Error("catalog.tenant_required", "Products are grouped inside a company."));
        }

        var ids = (input.ProductIds ?? []).Distinct().ToList();
        if (ids.Count is 0 or > MaxAssignment)
        {
            var message = $"Send 1 to {MaxAssignment} product ids.";
            return Result.Failure<int>(new Error(
                "catalog.group_assignment_invalid",
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/productIds"] = [message] }));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tenantId, cancellationToken);
        var groupId = input.GroupId is { } group ? new ProductGroupId(group) : (ProductGroupId?)null;
        if (groupId is { } wanted && !await db.ProductGroups.AnyAsync(entity => entity.Id == wanted, cancellationToken))
        {
            return Result.Failure<int>(NotFound);
        }

        var productIds = ids.Select(productId => new ProductId(productId)).ToList();
        var products = await db.Products.Where(product => productIds.Contains(product.Id)).ToListAsync(cancellationToken);
        if (products.Count != ids.Count)
        {
            return Result.Failure<int>(new Error("catalog.not_found", "No product or price list has that id."));
        }

        var now = clock.UtcNow;
        var moved = products.Count(product => product.MoveToGroup(groupId, now, tenant.UserId));
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<int>(new Error(
                "catalog.write_contended",
                "Another change to one of these products happened at the same time; try again."));
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(moved);
    }

    /// <summary>The company's whole tree as (id, parent), read under row-level security.</summary>
    private async Task<Dictionary<Guid, Guid?>> TreeAsync(CancellationToken cancellationToken) =>
        (await db.ProductGroups
            .AsNoTracking()
            .Select(group => new { group.Id, group.ParentId })
            .ToListAsync(cancellationToken))
            .ToDictionary(group => group.Id.Value, group => group.ParentId?.Value);

    private async Task<Result<ProductGroupView>> SaveAsync(ProductGroup group, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<ProductGroupView>(Stale);
        }

        var count = await db.Products.CountAsync(product => product.GroupId == group.Id, cancellationToken);
        return Result.Success(View(group, count));
    }

    /// <summary>The company's tree lock; transaction-scoped, so it holds only inside the write's open transaction.</summary>
    private async Task LockAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The product tree lock is taken inside the write's transaction.");
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({LockPrefix + tenantId.Value}))",
            cancellationToken);
    }

    private static Error ParentNotFound()
    {
        const string Message = "The parent group does not exist.";
        return new Error(
            "catalog.group_not_found",
            Message,
            new Dictionary<string, IReadOnlyList<string>> { ["/parentId"] = [Message] });
    }

    private static ProductGroupView View(ProductGroup group, int productCount) =>
        new(group.Id.Value, group.ParentId?.Value, group.Name, group.Version, productCount);
}
