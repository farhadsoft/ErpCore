using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Records;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Domain;

/// <summary>
/// A folder of the product tree: a name and an optional parent. A group is never a product, so a document line or a stock
/// row can never point at one. The tree rules (no cycle, at most <see cref="ProductGroupTree.MaxDepth"/> levels, delete only when
/// empty) need the whole tree and live in <see cref="GroupTree"/> and the service that locks it.
/// </summary>
internal sealed class ProductGroup : ITenantOwned
{
    public const int NameMaxLength = 200;

    private ProductGroup()
    {
        Name = string.Empty;
    }

    public ProductGroupId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public ProductGroupId? ParentId { get; private set; }

    [NotPersonalData("a product group name is catalog data, not a person's name")]
    public string Name { get; private set; }

    /// <summary>1 on creation, plus one per change; EF refuses an update whose original version no longer matches.</summary>
    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public static Result<ProductGroup> Create(
        TenantId tenantId,
        ProductGroupId? parentId,
        string name,
        DateTimeOffset now,
        Guid? userId)
    {
        if (NameProblem(name) is { } invalid)
        {
            return Result.Failure<ProductGroup>(invalid);
        }

        return Result.Success(new ProductGroup
        {
            Id = ProductGroupId.New(),
            TenantId = tenantId,
            ParentId = parentId,
            Name = name.Trim(),
            Version = 1,
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = userId,
            UpdatedBy = userId,
        });
    }

    public Result Rename(string name, DateTimeOffset now, Guid? userId)
    {
        if (NameProblem(name) is { } invalid)
        {
            return Result.Failure(invalid);
        }

        Name = name.Trim();
        Touch(now, userId);
        return Result.Success();
    }

    /// <summary>Re-parents the group; the caller has already checked the move with <see cref="GroupTree.MoveProblem"/>.</summary>
    public void MoveTo(ProductGroupId? parentId, DateTimeOffset now, Guid? userId)
    {
        ParentId = parentId;
        Touch(now, userId);
    }

    private void Touch(DateTimeOffset now, Guid? userId)
    {
        Version++;
        UpdatedAt = now;
        UpdatedBy = userId;
    }

    private static Error? NameProblem(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > NameMaxLength)
        {
            const string Message = "A product group name is 1 to 200 characters.";
            return new Error(
                "catalog.group_name_invalid",
                Message,
                new Dictionary<string, IReadOnlyList<string>> { ["/name"] = [Message] });
        }

        return null;
    }
}

/// <summary>The product tree's rules: the shared group-tree rules with the <c>catalog.</c> error codes.</summary>
internal static class ProductGroupTree
{
    public const int MaxDepth = GroupTree.MaxDepth;

    public static readonly GroupTree Rules = new("catalog", "product");
}
