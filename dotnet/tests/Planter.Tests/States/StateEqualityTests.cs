using Planter.States;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.States;

public class StateEqualityTests
{
    private static GroundFact Mature(string tree) => new("mature", Constant.Of(tree));

    private static GroundFact At(string who, string where) => new("at", Constant.Of(who), Constant.Of(where));

    private static readonly GroundFact AxeAvailable = new("axeAvailable");

    [Fact]
    public void SameFacts_DifferentConstructionOrder_AreEqualWithEqualHashes()
    {
        var a = State.From([Mature("oak3"), Mature("birch7"), AxeAvailable, At("agent", "camp")]);
        var b = State.From([At("agent", "camp"), AxeAvailable, Mature("birch7"), Mature("oak3")]);

        Assert.True(a.Equals(b));
        Assert.True(b.Equals(a));
        Assert.True(a == b);
        Assert.False(a != b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void SameFacts_DifferentDerivationPaths_AreEqualWithEqualHashes()
    {
        // Path 1: built directly via From.
        var viaFrom = State.From([Mature("oak3"), AxeAvailable]);

        // Path 2: built by Add-ing one at a time in a different order.
        var viaAdds = State.Empty.Add(AxeAvailable).Add(Mature("oak3"));

        // Path 3: adds an extra fact, then removes it — same end state via a longer path.
        var viaAddThenRemove = State.Empty
            .Add(Mature("oak3"))
            .Add(Mature("birch7"))
            .Add(AxeAvailable)
            .Remove(Mature("birch7"));

        Assert.True(viaFrom.Equals(viaAdds));
        Assert.True(viaFrom.Equals(viaAddThenRemove));
        Assert.Equal(viaFrom.GetHashCode(), viaAdds.GetHashCode());
        Assert.Equal(viaFrom.GetHashCode(), viaAddThenRemove.GetHashCode());
    }

    [Fact]
    public void ExtraFact_MakesStatesUnequal()
    {
        var smaller = State.From([Mature("oak3")]);
        var larger = State.From([Mature("oak3"), AxeAvailable]);

        Assert.False(smaller.Equals(larger));
        Assert.False(larger.Equals(smaller));
        Assert.True(smaller != larger);
    }

    [Fact]
    public void MissingFact_MakesStatesUnequal()
    {
        var a = State.From([Mature("oak3"), AxeAvailable]);
        var b = State.From([Mature("oak3")]);

        Assert.False(a.Equals(b));
    }

    [Fact]
    public void DifferentArgument_MakesStatesUnequal()
    {
        var a = State.From([Mature("oak3")]);
        var b = State.From([Mature("birch7")]);

        Assert.False(a.Equals(b));
        Assert.NotEqual(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Equals_NeverThrows()
    {
        var state = State.From([Mature("oak3")]);

        Assert.False(state.Equals(null));
        Assert.True(state.Equals(state));
        Assert.False(state.Equals((object?)"not a state"));
        Assert.True(state.Equals((object?)state));
        Assert.False(State.Empty.Equals(State.Empty.Add(Mature("oak3"))));
    }

    [Fact]
    public void GetHashCode_IsStableAcrossCalls()
    {
        var state = State.From([Mature("oak3"), AxeAvailable, At("agent", "camp")]);

        var first = state.GetHashCode();
        var second = state.GetHashCode();

        Assert.Equal(first, second);
    }

    [Fact]
    public void EmptyState_EqualsEmptyState()
    {
        Assert.True(State.Empty.Equals(State.Empty));
        Assert.Equal(State.Empty.GetHashCode(), State.From([]).GetHashCode());
    }
}