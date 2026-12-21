using ErpCore.Modules.Parties.Domain;

namespace ErpCore.Modules.Parties.Tests;

/// <summary>
/// The counterparty tree rules, the shared group tree as Parties calls it: a group never moves under itself or a subgroup,
/// no group, its subtree included, sits deeper than five levels, and the refusals carry the <c>parties.</c> codes.
/// </summary>
public sealed class PartyGroupTreeTests
{
    [Fact]
    public void A_group_cannot_move_under_itself_or_a_descendant()
    {
        var (parents, chain) = Chain(3);

        Assert.Equal("parties.group_cycle", PartyGroupTree.Rules.MoveProblem(parents, chain[0], chain[0])?.Code);
        Assert.Equal("parties.group_cycle", PartyGroupTree.Rules.MoveProblem(parents, chain[0], chain[2])?.Code);
        Assert.Null(PartyGroupTree.Rules.MoveProblem(parents, chain[2], chain[0]));
    }

    [Fact]
    public void A_sixth_level_is_refused_on_create_and_on_a_move_of_a_subtree()
    {
        var (parents, chain) = Chain(5);
        Assert.Equal("parties.group_too_deep", PartyGroupTree.Rules.CreateProblem(parents, chain[4])?.Code);

        var other = Guid.CreateVersion7();
        var otherChild = Guid.CreateVersion7();
        parents[other] = null;
        parents[otherChild] = other;

        // Level 4 + a subtree of 2 levels = 6; level 3 + 2 = 5 fits.
        Assert.Equal("parties.group_too_deep", PartyGroupTree.Rules.MoveProblem(parents, other, chain[3])?.Code);
        Assert.Null(PartyGroupTree.Rules.MoveProblem(parents, other, chain[2]));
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
