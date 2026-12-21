using ErpCore.SharedKernel;

namespace ErpCore.Modules.Catalog.Application;

/// <summary>
/// The product tree: groups and subgroups a product list is browsed by. Every write of one company runs under one tree lock,
/// so two moves at the same time cannot build a cycle or a sixth level between them.
/// </summary>
internal interface IProductGroupService
{
    /// <summary>Every group of the company as a flat list ordered by name; the client builds the tree from <c>parentId</c>.</summary>
    Task<Result<IReadOnlyList<ProductGroupView>>> ListAsync(CancellationToken cancellationToken);

    Task<Result<ProductGroupView>> CreateAsync(ProductGroupInput input, CancellationToken cancellationToken);

    Task<Result<ProductGroupView>> RenameAsync(Guid id, ProductGroupRename input, CancellationToken cancellationToken);

    Task<Result<ProductGroupView>> MoveAsync(Guid id, ProductGroupMove input, CancellationToken cancellationToken);

    /// <summary>Deletes a group that holds no subgroup and no product, marked or inactive ones included.</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Puts products into a group, or at the top with a null group. Unknown ids refuse the whole request.</summary>
    Task<Result<int>> AssignAsync(ProductGroupAssignment input, CancellationToken cancellationToken);
}

/// <summary><c>{"name":"Drinks","parentId":null}</c></summary>
internal sealed record ProductGroupInput(string? Name, Guid? ParentId);

/// <summary><c>{"name":"Soft drinks","version":1}</c></summary>
internal sealed record ProductGroupRename(string? Name, int Version);

/// <summary><c>{"parentId":"…","version":1}</c>; a null parentId moves the group to the top.</summary>
internal sealed record ProductGroupMove(Guid? ParentId, int Version);

/// <summary><c>{"productIds":["…"],"groupId":"…"}</c>; a null groupId takes the products out of every group.</summary>
internal sealed record ProductGroupAssignment(IReadOnlyList<Guid>? ProductIds, Guid? GroupId);

internal sealed record ProductGroupView(Guid Id, Guid? ParentId, string Name, int Version, int ProductCount);
