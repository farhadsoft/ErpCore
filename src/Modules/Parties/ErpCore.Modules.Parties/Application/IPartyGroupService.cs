using ErpCore.SharedKernel;

namespace ErpCore.Modules.Parties.Application;

/// <summary>
/// The counterparty tree: groups and subgroups the customer and supplier lists are browsed by, one tree for both. Every write of one company runs under one tree lock,
/// so two moves at the same time cannot build a cycle or a sixth level between them.
/// </summary>
internal interface IPartyGroupService
{
    /// <summary>Every group of the company as a flat list ordered by name; the client builds the tree from <c>parentId</c>.</summary>
    Task<Result<IReadOnlyList<PartyGroupView>>> ListAsync(CancellationToken cancellationToken);

    Task<Result<PartyGroupView>> CreateAsync(PartyGroupInput input, CancellationToken cancellationToken);

    Task<Result<PartyGroupView>> RenameAsync(Guid id, PartyGroupRename input, CancellationToken cancellationToken);

    Task<Result<PartyGroupView>> MoveAsync(Guid id, PartyGroupMove input, CancellationToken cancellationToken);

    /// <summary>Deletes a group that holds no subgroup and no party, inactive ones included.</summary>
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Puts parties into a group, or at the top with a null group. Unknown ids refuse the whole request.</summary>
    Task<Result<int>> AssignAsync(PartyGroupAssignment input, CancellationToken cancellationToken);
}

/// <summary><c>{"name":"Buyers","parentId":null}</c></summary>
internal sealed record PartyGroupInput(string? Name, Guid? ParentId);

/// <summary><c>{"name":"Wholesale","version":1}</c></summary>
internal sealed record PartyGroupRename(string? Name, int Version);

/// <summary><c>{"parentId":"…","version":1}</c>; a null parentId moves the group to the top.</summary>
internal sealed record PartyGroupMove(Guid? ParentId, int Version);

/// <summary><c>{"partyIds":["…"],"groupId":"…"}</c>; a null groupId takes the parties out of every group.</summary>
internal sealed record PartyGroupAssignment(IReadOnlyList<Guid>? PartyIds, Guid? GroupId);

internal sealed record PartyGroupView(Guid Id, Guid? ParentId, string Name, int Version, int PartyCount);
