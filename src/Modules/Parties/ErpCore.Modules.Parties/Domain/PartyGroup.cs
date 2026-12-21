using ErpCore.Infrastructure.Persistence;
using ErpCore.Infrastructure.Records;
using ErpCore.SharedKernel;

namespace ErpCore.Modules.Parties.Domain;

/// <summary>
/// A folder of the counterparty tree: a name and an optional parent, one tree shared by customers and suppliers. A group
/// is never a party, so a document can never name one as its customer or supplier. The tree rules (no cycle, at most
/// <see cref="PartyGroupTree.MaxDepth"/> levels, delete only when empty) need the whole tree and live in <see cref="GroupTree"/> and the
/// service that locks it.
/// </summary>
internal sealed class PartyGroup : ITenantOwned
{
    public const int NameMaxLength = 200;

    private PartyGroup()
    {
        Name = string.Empty;
    }

    public PartyGroupId Id { get; private set; }

    public TenantId TenantId { get; private set; }

    public PartyGroupId? ParentId { get; private set; }

    [NotPersonalData("a counterparty group name is a folder label, not a person's name")]
    public string Name { get; private set; }

    /// <summary>1 on creation, plus one per change; EF refuses an update whose original version no longer matches.</summary>
    public int Version { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public Guid? UpdatedBy { get; private set; }

    public static Result<PartyGroup> Create(
        TenantId tenantId,
        PartyGroupId? parentId,
        string name,
        DateTimeOffset now,
        Guid? userId)
    {
        if (NameProblem(name) is { } invalid)
        {
            return Result.Failure<PartyGroup>(invalid);
        }

        return Result.Success(new PartyGroup
        {
            Id = PartyGroupId.New(),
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
    public void MoveTo(PartyGroupId? parentId, DateTimeOffset now, Guid? userId)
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
            const string Message = "A counterparty group name is 1 to 200 characters.";
            return new Error(
                "parties.group_name_invalid",
                Message,
                new Dictionary<string, IReadOnlyList<string>> { ["/name"] = [Message] });
        }

        return null;
    }
}

/// <summary>The counterparty tree's rules: the shared group-tree rules with the <c>parties.</c> error codes.</summary>
internal static class PartyGroupTree
{
    public const int MaxDepth = GroupTree.MaxDepth;

    public static readonly GroupTree Rules = new("parties", "counterparty");
}
