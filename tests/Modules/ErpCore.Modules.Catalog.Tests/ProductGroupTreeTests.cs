using ErpCore.Infrastructure.Records;
using ErpCore.Modules.Catalog.Domain;

namespace ErpCore.Modules.Catalog.Tests;

/// <summary>
/// The product tree rules, the shared <see cref="GroupTree"/> as Catalog calls it: a group never moves under itself or a subgroup, and no group, its subtree included, sits deeper
/// than five levels.
/// </summary>
public sealed class ProductGroupTreeTests
{
    [Fact]
    public void A_group_cannot_move_under_itself_or_a_descendant()
    {
        var (parents, chain) = Chain(3);

        Assert.Equal("catalog.group_cycle", ProductGroupTree.Rules.MoveProblem(parents, chain[0], chain[0])?.Code);
        Assert.Equal("catalog.group_cycle", ProductGroupTree.Rules.MoveProblem(parents, chain[0], chain[2])?.Code);
        Assert.Null(ProductGroupTree.Rules.MoveProblem(parents, chain[2], chain[0]));
        Assert.Null(ProductGroupTree.Rules.MoveProblem(parents, chain[1], null));
    }

    [Fact]
    public void A_sixth_level_is_refused_on_create()
    {
        var (parents, chain) = Chain(5);

        Assert.Null(ProductGroupTree.Rules.CreateProblem(parents, chain[3]));
        Assert.Equal("catalog.group_too_deep", ProductGroupTree.Rules.CreateProblem(parents, chain[4])?.Code);
        Assert.Null(ProductGroupTree.Rules.CreateProblem(parents, null));
    }

    [Fact]
    public void A_move_counts_the_moved_subtree()
    {
        var (parents, chain) = Chain(3);
        var other = Guid.CreateVersion7();
        var otherChild = Guid.CreateVersion7();
        var otherGrandchild = Guid.CreateVersion7();
        parents[other] = null;
        parents[otherChild] = other;
        parents[otherGrandchild] = otherChild;

        // Level 3 + a subtree of 3 levels = 6.
        Assert.Equal("catalog.group_too_deep", ProductGroupTree.Rules.MoveProblem(parents, other, chain[2])?.Code);

        // Level 2 + 3 = 5 fits.
        Assert.Null(ProductGroupTree.Rules.MoveProblem(parents, other, chain[1]));
    }

    [Fact]
    public void Subtree_holds_the_root_and_every_descendant_only()
    {
        var (parents, chain) = Chain(4);
        var sibling = Guid.CreateVersion7();
        parents[sibling] = chain[0];

        Assert.Equal(
            new HashSet<Guid> { chain[1], chain[2], chain[3] },
            GroupTree.Subtree(parents, chain[1]).ToHashSet());
        Assert.Equal(1, GroupTree.Level(parents, chain[0]));
        Assert.Equal(4, GroupTree.Level(parents, chain[3]));
        Assert.Equal(3, GroupTree.Height(parents, chain[1]));
    }

    /// <summary>A straight chain of groups: chain[0] at the top, each next one under the previous.</summary>
    private static (Dictionary<Guid, Guid?> Parents, List<Guid> Chain) Chain(int length)
    {
        var parents = new Dictionary<Guid, Guid?>();
        var chain = new List<Guid>();
        Guid? parent = null;
        for (var level = 0; level < length; level++)
        {
            var id = Guid.CreateVersion7();
            parents[id] = parent;
            chain.Add(id);
            parent = id;
        }

        return (parents, chain);
    }
}
