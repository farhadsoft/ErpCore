using ErpCore.SharedKernel;

namespace ErpCore.Infrastructure.Records;

/// <summary>
/// The rules of a folder tree of one company (the product tree, the counterparty tree), over the whole tree
/// as (id, parent) pairs: a group never moves under itself or one of its subgroups, and no group, its subtree included, sits deeper than
/// <see cref="MaxDepth"/> levels. Pure, so the checks are unit-tested without a database; each module runs them under its own per-company
/// tree lock. The error codes carry the module's prefix (<c>catalog.group_cycle</c>, <c>parties.group_cycle</c>).
/// </summary>
public sealed class GroupTree(string codePrefix, string treeName)
{
    /// <summary>The deepest level a group may sit on: a top-level group is level 1.</summary>
    public const int MaxDepth = 5;

    public string CycleCode => codePrefix + ".group_cycle";

    public string TooDeepCode => codePrefix + ".group_too_deep";

    /// <summary>The level of <paramref name="id"/>: 1 for a top-level group. A cycle in stored data throws rather than loops.</summary>
    public static int Level(IReadOnlyDictionary<Guid, Guid?> parents, Guid id)
    {
        var level = 1;
        var current = id;
        while (parents.GetValueOrDefault(current) is { } parent)
        {
            current = parent;
            level++;
            if (level > parents.Count + 1)
            {
                throw new InvalidOperationException($"The group tree has a cycle through {id}.");
            }
        }

        return level;
    }

    /// <summary>How many levels the subtree under <paramref name="id"/> spans, the group itself included: 1 for a leaf.</summary>
    public static int Height(IReadOnlyDictionary<Guid, Guid?> parents, Guid id)
    {
        var children = parents
            .Where(pair => pair.Value == id)
            .Select(pair => pair.Key)
            .ToList();
        return 1 + (children.Count == 0 ? 0 : children.Max(child => Height(parents, child)));
    }

    /// <summary>The ids of <paramref name="root"/> and every group below it.</summary>
    public static IReadOnlySet<Guid> Subtree(IReadOnlyDictionary<Guid, Guid?> parents, Guid root)
    {
        var found = new HashSet<Guid> { root };
        var queue = new Queue<Guid>([root]);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var (child, parent) in parents)
            {
                if (parent == current && found.Add(child))
                {
                    queue.Enqueue(child);
                }
            }
        }

        return found;
    }

    /// <summary>Why a new group cannot go under <paramref name="parentId"/>; null when it can.</summary>
    public Error? CreateProblem(IReadOnlyDictionary<Guid, Guid?> parents, Guid? parentId)
    {
        if (parentId is not { } parent)
        {
            return null;
        }

        return Level(parents, parent) + 1 > MaxDepth ? TooDeep() : null;
    }

    /// <summary>
    /// Why <paramref name="id"/> cannot move under <paramref name="parentId"/>; null when it can. A group cannot go under itself or under
    /// one of its own descendants (a cycle), and its whole subtree must still fit in <see cref="MaxDepth"/> levels at the new place.
    /// </summary>
    public Error? MoveProblem(IReadOnlyDictionary<Guid, Guid?> parents, Guid id, Guid? parentId)
    {
        if (parentId is not { } parent)
        {
            return Height(parents, id) > MaxDepth ? TooDeep() : null;
        }

        if (Subtree(parents, id).Contains(parent))
        {
            return new Error(
                CycleCode,
                "A group cannot be moved under itself or under one of its own subgroups.",
                new Dictionary<string, IReadOnlyList<string>> { ["/parentId"] = ["A group cannot be moved under itself or its subgroups."] });
        }

        return Level(parents, parent) + Height(parents, id) > MaxDepth ? TooDeep() : null;
    }

    private Error TooDeep()
    {
        var message = $"The {treeName} tree is at most {MaxDepth} levels deep.";
        return new Error(
            TooDeepCode,
            message,
            new Dictionary<string, IReadOnlyList<string>> { ["/parentId"] = [message] });
    }
}
