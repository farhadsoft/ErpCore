using ErpCore.Infrastructure.Tenancy;
using ErpCore.Modules.Parties.Application;
using ErpCore.Modules.Parties.Domain;
using ErpCore.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace ErpCore.Modules.Parties.Infrastructure;

/// <summary>
/// Writes the counterparty tree. Each write takes the company's tree lock (a transaction-scoped advisory lock) before it reads the tree, so
/// the cycle and depth rules of <see cref="PartyGroupTree.Rules"/> hold also for two moves at the same time, and a delete cannot race an
/// assignment into the group it removes. Every id is read through the context, under row-level security: a foreign key check alone
/// would accept another company's group.
/// </summary>
internal sealed class PartyGroupService(PartiesDbContext db, ITenantContext tenant, IClock clock) : IPartyGroupService
{
    /// <summary>Not the bare company id the Ledger locks, nor the product tree's key, so tree edits wait on nothing else.</summary>
    internal const string LockPrefix = "parties.groups:";

    /// <summary>The most parties one assignment moves; a bigger selection is split by the client.</summary>
    internal const int MaxAssignment = 500;

    private static readonly Error NotFound = new("parties.group_not_found", "No counterparty group has that id.");

    private static readonly Error NotEmpty = new(
        "parties.group_not_empty",
        "Only an empty group can be deleted: move its subgroups and parties out first.");

    private static readonly Error Stale = new(
        "parties.group_stale",
        "The group changed since it was loaded; reload and try again.");

    public async Task<Result<IReadOnlyList<PartyGroupView>>> ListAsync(CancellationToken cancellationToken)
    {
        var counts = await db.Parties
            .Where(party => party.GroupId != null)
            .GroupBy(party => party.GroupId)
            .Select(group => new { group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Key!.Value, row => row.Count, cancellationToken);
        var groups = await db.PartyGroups.AsNoTracking().OrderBy(group => group.Name).ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<PartyGroupView>>(
            [.. groups.Select(group => View(group, counts.GetValueOrDefault(group.Id)))]);
    }

    public async Task<Result<PartyGroupView>> CreateAsync(PartyGroupInput input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PartyGroupView>(new Error("parties.tenant_required", "A counterparty group is created inside a company."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tenantId, cancellationToken);
        var parents = await TreeAsync(cancellationToken);
        var parentId = input.ParentId is { } parent ? new PartyGroupId(parent) : (PartyGroupId?)null;
        if (parentId is { } wanted && !parents.ContainsKey(wanted.Value))
        {
            return Result.Failure<PartyGroupView>(ParentNotFound());
        }

        if (PartyGroupTree.Rules.CreateProblem(parents, parentId?.Value) is { } invalid)
        {
            return Result.Failure<PartyGroupView>(invalid);
        }

        var created = PartyGroup.Create(tenantId, parentId, input.Name ?? string.Empty, clock.UtcNow, tenant.UserId);
        if (created.IsFailure)
        {
            return Result.Failure<PartyGroupView>(created.Error!);
        }

        db.PartyGroups.Add(created.Value);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result.Success(View(created.Value, 0));
    }

    public async Task<Result<PartyGroupView>> RenameAsync(Guid id, PartyGroupRename input, CancellationToken cancellationToken)
    {
        var group = await db.PartyGroups.FirstOrDefaultAsync(entity => entity.Id == new PartyGroupId(id), cancellationToken);
        if (group is null)
        {
            return Result.Failure<PartyGroupView>(NotFound);
        }

        if (group.Version != input.Version)
        {
            return Result.Failure<PartyGroupView>(Stale);
        }

        var renamed = group.Rename(input.Name ?? string.Empty, clock.UtcNow, tenant.UserId);
        if (renamed.IsFailure)
        {
            return Result.Failure<PartyGroupView>(renamed.Error!);
        }

        return await SaveAsync(group, cancellationToken);
    }

    public async Task<Result<PartyGroupView>> MoveAsync(Guid id, PartyGroupMove input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<PartyGroupView>(new Error("parties.tenant_required", "A counterparty group is moved inside a company."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tenantId, cancellationToken);
        var group = await db.PartyGroups.FirstOrDefaultAsync(entity => entity.Id == new PartyGroupId(id), cancellationToken);
        if (group is null)
        {
            return Result.Failure<PartyGroupView>(NotFound);
        }

        if (group.Version != input.Version)
        {
            return Result.Failure<PartyGroupView>(Stale);
        }

        var parents = await TreeAsync(cancellationToken);
        var parentId = input.ParentId is { } parent ? new PartyGroupId(parent) : (PartyGroupId?)null;
        if (parentId is { } wanted && !parents.ContainsKey(wanted.Value))
        {
            return Result.Failure<PartyGroupView>(ParentNotFound());
        }

        if (PartyGroupTree.Rules.MoveProblem(parents, group.Id.Value, parentId?.Value) is { } invalid)
        {
            return Result.Failure<PartyGroupView>(invalid);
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
            return Result.Failure(new Error("parties.tenant_required", "A counterparty group is deleted inside a company."));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tenantId, cancellationToken);
        var groupId = new PartyGroupId(id);
        var group = await db.PartyGroups.FirstOrDefaultAsync(entity => entity.Id == groupId, cancellationToken);
        if (group is null)
        {
            return Result.Failure(NotFound);
        }

        var hasChildren = await db.PartyGroups.AnyAsync(entity => entity.ParentId == groupId, cancellationToken);
        var hasParties = await db.Parties.AnyAsync(party => party.GroupId == groupId, cancellationToken);
        if (hasChildren || hasParties)
        {
            return Result.Failure(NotEmpty);
        }

        db.PartyGroups.Remove(group);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            PartyGroupKeys.Violated(exception, PartyGroupKeys.PartyGroupForeignKey)
            || PartyGroupKeys.Violated(exception, PartyGroupKeys.ParentForeignKey))
        {
            // A party save does not take the tree lock, so a party can land in the group between the check above and the delete.
            db.ChangeTracker.Clear();
            return Result.Failure(NotEmpty);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<int>> AssignAsync(PartyGroupAssignment input, CancellationToken cancellationToken)
    {
        if (tenant.Current is not { } tenantId)
        {
            return Result.Failure<int>(new Error("parties.tenant_required", "Parties are grouped inside a company."));
        }

        var ids = (input.PartyIds ?? []).Distinct().ToList();
        if (ids.Count is 0 or > MaxAssignment)
        {
            var message = $"Send 1 to {MaxAssignment} party ids.";
            return Result.Failure<int>(new Error(
                "parties.group_assignment_invalid",
                message,
                new Dictionary<string, IReadOnlyList<string>> { ["/partyIds"] = [message] }));
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockAsync(tenantId, cancellationToken);
        var groupId = input.GroupId is { } group ? new PartyGroupId(group) : (PartyGroupId?)null;
        if (groupId is { } wanted && !await db.PartyGroups.AnyAsync(entity => entity.Id == wanted, cancellationToken))
        {
            return Result.Failure<int>(NotFound);
        }

        var partyIds = ids.Select(partyId => new PartyId(partyId)).ToList();
        var parties = await db.Parties.Where(party => partyIds.Contains(party.Id)).ToListAsync(cancellationToken);
        if (parties.Count != ids.Count)
        {
            return Result.Failure<int>(new Error("parties.not_found", "No customer or supplier has that id."));
        }

        var now = clock.UtcNow;
        var moved = 0;
        foreach (var party in parties)
        {
            // One refused record refuses the whole request: nothing is saved and the transaction rolls back.
            var move = party.MoveToGroup(groupId, now, tenant.UserId);
            if (move.IsFailure)
            {
                db.ChangeTracker.Clear();
                return Result.Failure<int>(move.Error!);
            }

            moved += move.Value ? 1 : 0;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<int>(new Error(
                "parties.write_contended",
                "Another change to one of these parties happened at the same time; try again."));
        }

        await transaction.CommitAsync(cancellationToken);
        return Result.Success(moved);
    }

    /// <summary>The company's whole tree as (id, parent), read under row-level security.</summary>
    private async Task<Dictionary<Guid, Guid?>> TreeAsync(CancellationToken cancellationToken) =>
        (await db.PartyGroups
            .AsNoTracking()
            .Select(group => new { group.Id, group.ParentId })
            .ToListAsync(cancellationToken))
            .ToDictionary(group => group.Id.Value, group => group.ParentId?.Value);

    private async Task<Result<PartyGroupView>> SaveAsync(PartyGroup group, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return Result.Failure<PartyGroupView>(Stale);
        }

        var count = await db.Parties.CountAsync(party => party.GroupId == group.Id, cancellationToken);
        return Result.Success(View(group, count));
    }

    /// <summary>The company's tree lock; transaction-scoped, so it holds only inside the write's open transaction.</summary>
    private async Task LockAsync(TenantId tenantId, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The counterparty tree lock is taken inside the write's transaction.");
        }

        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({LockPrefix + tenantId.Value}))",
            cancellationToken);
    }

    private static Error ParentNotFound()
    {
        const string Message = "The parent group does not exist.";
        return new Error(
            "parties.group_not_found",
            Message,
            new Dictionary<string, IReadOnlyList<string>> { ["/parentId"] = [Message] });
    }

    private static PartyGroupView View(PartyGroup group, int partyCount) =>
        new(group.Id.Value, group.ParentId?.Value, group.Name, group.Version, partyCount);
}
