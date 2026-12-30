using Planter.States;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.States;

// Groundness is a compile-time property here, not something this suite can exercise at runtime:
// `State.Empty.Add(new Fact("mature", new Variable("tree")))` does not compile — every admission
// point (`From`, `Add`, both `Apply` lists) accepts `GroundFact` only.
public class StateTests
{
    private static GroundFact Mature(string tree) => new("mature", Constant.Of(tree));

    private static GroundFact At(string who, string where) => new("at", Constant.Of(who), Constant.Of(where));

    private static readonly GroundFact AxeAvailable = new("axeAvailable");

    [Fact]
    public void Empty_HasNoFacts()
    {
        Assert.Equal(0, State.Empty.Count);
        Assert.Empty(State.Empty.Facts);
    }

    [Fact]
    public void From_DeduplicatesFacts()
    {
        var state = State.From([Mature("oak3"), Mature("oak3"), AxeAvailable]);

        Assert.Equal(2, state.Count);
        Assert.True(state.Contains(Mature("oak3")));
        Assert.True(state.Contains(AxeAvailable));
    }

    [Fact]
    public void Add_MakesFactPresent_WithoutMutatingOriginal()
    {
        var original = State.Empty;

        var derived = original.Add(Mature("oak3"));

        Assert.True(derived.Contains(Mature("oak3")));
        Assert.False(original.Contains(Mature("oak3")));
        Assert.Equal(0, original.Count);
        Assert.Empty(original.Facts);
    }

    [Fact]
    public void Add_RedundantFact_IsNoOp()
    {
        var state = State.From([Mature("oak3")]);

        var derived = state.Add(Mature("oak3"));

        Assert.Equal(1, derived.Count);
        Assert.True(derived.Contains(Mature("oak3")));
    }

    [Fact]
    public void Remove_MakesFactAbsent_WithoutMutatingOriginal()
    {
        var original = State.From([Mature("oak3"), AxeAvailable]);

        var derived = original.Remove(Mature("oak3"));

        Assert.False(derived.Contains(Mature("oak3")));
        Assert.True(derived.Contains(AxeAvailable));
        Assert.True(original.Contains(Mature("oak3")));
        Assert.Equal(2, original.Count);
    }

    [Fact]
    public void Remove_AbsentFact_IsNoOp()
    {
        var state = State.From([AxeAvailable]);

        var derived = state.Remove(Mature("oak3"));

        Assert.Equal(1, derived.Count);
        Assert.True(derived.Contains(AxeAvailable));
    }

    [Fact]
    public void Apply_MatchesNaiveSetArithmeticOracle()
    {
        GroundFact[] initial = [Mature("oak3"), Mature("birch7"), AxeAvailable];
        GroundFact[] deletes = [Mature("oak3")];
        GroundFact[] adds = [new("log", Constant.Of("oak3")), new("felled", Constant.Of("oak3"))];

        var oracle = new HashSet<GroundFact>(initial);
        oracle.ExceptWith(deletes);
        oracle.UnionWith(adds);

        var state = State.From(initial).Apply(deletes, adds);

        Assert.Equal(oracle.Count, state.Count);
        Assert.Equal(oracle.Count, state.Facts.Count());
        foreach (var fact in oracle)
        {
            Assert.True(state.Contains(fact));
        }
    }

    [Fact]
    public void Apply_LeavesOriginalStateUnchanged()
    {
        var original = State.From([Mature("oak3"), AxeAvailable]);
        var log = new GroundFact("log", Constant.Of("oak3"));

        var derived = original.Apply(deletes: [Mature("oak3")], adds: [log]);

        Assert.True(original.Contains(Mature("oak3")));
        Assert.False(original.Contains(log));
        Assert.Equal(2, original.Count);
        Assert.Equal(2, original.Facts.Count());

        Assert.False(derived.Contains(Mature("oak3")));
        Assert.True(derived.Contains(log));
    }

    [Fact]
    public void Apply_FactInBothDeletesAndAdds_EndsUpPresent()
    {
        var state = State.From([Mature("oak3")]);

        var derived = state.Apply(deletes: [Mature("oak3")], adds: [Mature("oak3")]);

        Assert.True(derived.Contains(Mature("oak3")));
        Assert.Equal(1, derived.Count);
    }

    [Fact]
    public void Apply_RedundantDeleteAndAdd_AreNoOps()
    {
        var state = State.From([Mature("oak3")]);

        var derived = state.Apply(
            deletes: [new GroundFact("sapling", Constant.Of("oak3"))],
            adds: [Mature("oak3")]);

        Assert.Equal(1, derived.Count);
        Assert.True(derived.Contains(Mature("oak3")));
    }

    [Fact]
    public void Derivation_SharesUntouchedBucket_ByReference()
    {
        var original = State.From([Mature("oak3"), At("agent", "camp")]);

        var derived = original.Add(Mature("birch7"));

        var untouchedKey = new FunctorKey("at", 2);
        Assert.True(original.Buckets.TryGetValue(untouchedKey, out var originalBucket));
        Assert.True(derived.Buckets.TryGetValue(untouchedKey, out var derivedBucket));
        Assert.Same(originalBucket, derivedBucket);
    }

    [Fact]
    public void Derivation_ReplacesOnlyTheTouchedBucket()
    {
        var original = State.From([Mature("oak3")]);

        var derived = original.Add(Mature("birch7"));

        var touchedKey = new FunctorKey("mature", 1);
        Assert.True(original.Buckets.TryGetValue(touchedKey, out var originalBucket));
        Assert.True(derived.Buckets.TryGetValue(touchedKey, out var derivedBucket));
        Assert.NotSame(originalBucket, derivedBucket);
    }

    [Fact]
    public void Contains_UnknownFunctorArity_IsFalse()
    {
        var state = State.From([Mature("oak3")]);

        Assert.False(state.Contains(At("agent", "camp")));
    }

    [Fact]
    public void Contains_SameFunctorDifferentArity_IsFalse()
    {
        var state = State.From([At("agent", "camp")]);

        Assert.False(state.Contains(new GroundFact("at", Constant.Of("agent"))));
    }

    [Fact]
    public void Facts_EnumeratesEveryFactAcrossBuckets()
    {
        GroundFact[] facts = [Mature("oak3"), Mature("birch7"), AxeAvailable, At("agent", "camp")];

        var state = State.From(facts);

        Assert.Equal(facts.Length, state.Facts.Count());
        foreach (var fact in facts)
        {
            Assert.Contains(fact, state.Facts);
        }
    }
}