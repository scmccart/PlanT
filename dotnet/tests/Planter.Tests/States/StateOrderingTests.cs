using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.States;

public class StateOrderingTests
{
    private static GroundFact Mature(string tree) => new("mature", Constant.Of(tree));

    private static Fact MaturePattern(Variable tree) => new("mature", tree);

    // A total order over the mature/1 bucket by rendered text (`mature(birch7)` < `mature(cedar1)`
    // < `mature(oak3)`, ordinally), so ascending/descending yield order is unambiguous to assert on.
    private static readonly IComparer<GroundFact> Ascending =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));

    private static readonly IComparer<GroundFact> Descending =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

    private sealed class ThrowingComparer : IComparer<GroundFact>
    {
        public int Compare(GroundFact? x, GroundFact? y) =>
            throw new InvalidOperationException("Comparer must not be invoked on the ground fast path.");
    }

    [Fact]
    public void Ordering_ReversesYieldOrder_ButYieldsTheIdenticalMatchSet()
    {
        var state = State.From([Mature("oak3"), Mature("birch7"), Mature("cedar1")]);
        var tree = new Variable("tree");

        var unordered = state.Match(MaturePattern(tree), Substitution.Empty).Select(m => m.Fact).ToList();
        var ascending = state.Match(MaturePattern(tree), Substitution.Empty, Ascending).Select(m => m.Fact).ToList();
        var descending = state.Match(MaturePattern(tree), Substitution.Empty, Descending).Select(m => m.Fact).ToList();

        Assert.Equal(new HashSet<GroundFact>(unordered), new HashSet<GroundFact>(ascending));
        Assert.Equal(new HashSet<GroundFact>(unordered), new HashSet<GroundFact>(descending));
        Assert.Equal(ascending, Enumerable.Reverse(descending));
    }

    [Fact]
    public void Ordering_AscendingComparer_YieldsSortedOrder()
    {
        var state = State.From([Mature("oak3"), Mature("birch7"), Mature("cedar1")]);
        var tree = new Variable("tree");

        var matches = state.Match(MaturePattern(tree), Substitution.Empty, Ascending).Select(m => m.Fact).ToList();

        Assert.Equal([Mature("birch7"), Mature("cedar1"), Mature("oak3")], matches);
    }

    [Fact]
    public void Ordering_DescendingComparer_YieldsReverseSortedOrder()
    {
        var state = State.From([Mature("oak3"), Mature("birch7"), Mature("cedar1")]);
        var tree = new Variable("tree");

        var matches = state.Match(MaturePattern(tree), Substitution.Empty, Descending).Select(m => m.Fact).ToList();

        Assert.Equal([Mature("oak3"), Mature("cedar1"), Mature("birch7")], matches);
    }

    [Fact]
    public void PerCallOrdering_WinsOverDefault()
    {
        var state = State.From([Mature("oak3"), Mature("birch7"), Mature("cedar1")], defaultOrdering: Ascending);
        var tree = new Variable("tree");

        var matches = state.Match(MaturePattern(tree), Substitution.Empty, Descending).Select(m => m.Fact).ToList();

        Assert.Equal([Mature("oak3"), Mature("cedar1"), Mature("birch7")], matches);
    }

    [Fact]
    public void NullPerCallOrdering_FallsBackToDefault()
    {
        var state = State.From([Mature("oak3"), Mature("birch7"), Mature("cedar1")], defaultOrdering: Ascending);
        var tree = new Variable("tree");

        var matches = state.Match(MaturePattern(tree), Substitution.Empty).Select(m => m.Fact).ToList();

        Assert.Equal([Mature("birch7"), Mature("cedar1"), Mature("oak3")], matches);
    }

    [Fact]
    public void NoDefaultAndNoPerCallOrdering_IsUnordered_ButYieldsTheSameMatchSet()
    {
        var state = State.From([Mature("oak3"), Mature("birch7"), Mature("cedar1")]);
        var tree = new Variable("tree");

        var matches = state.Match(MaturePattern(tree), Substitution.Empty).Select(m => m.Fact).ToList();

        Assert.Equal(
            new HashSet<GroundFact>([Mature("oak3"), Mature("birch7"), Mature("cedar1")]),
            new HashSet<GroundFact>(matches));
    }

    [Fact]
    public void WithDefaultOrdering_Null_ClearsAnExistingDefault()
    {
        var withDefault = State.From([Mature("oak3"), Mature("birch7")], defaultOrdering: Ascending);

        var cleared = withDefault.WithDefaultOrdering(null);

        Assert.Same(Ascending, withDefault.DefaultOrdering);
        Assert.Null(cleared.DefaultOrdering);
    }

    [Fact]
    public void DefaultOrdering_SurvivesAddRemoveApplyDerivations()
    {
        var state = State.From([Mature("oak3")], defaultOrdering: Ascending);

        var added = state.Add(Mature("birch7")).Add(Mature("cedar1"));
        var removedThenReadded = added.Remove(Mature("oak3")).Add(Mature("oak3"));
        var applied = state.Apply(deletes: [], adds: [Mature("birch7"), Mature("cedar1")]);

        Assert.Same(Ascending, added.DefaultOrdering);
        Assert.Same(Ascending, removedThenReadded.DefaultOrdering);
        Assert.Same(Ascending, applied.DefaultOrdering);

        var tree = new Variable("tree");
        var matches = added.Match(MaturePattern(tree), Substitution.Empty).Select(m => m.Fact).ToList();
        Assert.Equal([Mature("birch7"), Mature("cedar1"), Mature("oak3")], matches);
    }

    [Fact]
    public void WithDefaultOrdering_DoesNotChangeFactSet_AndSharesBucketsByReference()
    {
        var original = State.From([Mature("oak3"), Mature("birch7")]);

        var ordered = original.WithDefaultOrdering(Ascending);

        Assert.True(ordered.Equals(original));
        Assert.Equal(original.Count, ordered.Count);
        Assert.Same(original.Buckets, ordered.Buckets);
    }

    [Fact]
    public void Equality_SameFacts_DifferentDefaultOrderings_AreEqualWithSameHash()
    {
        var withAscending = State.From([Mature("oak3"), Mature("birch7")], defaultOrdering: Ascending);
        var withDescending = State.From([Mature("oak3"), Mature("birch7")], defaultOrdering: Descending);
        var withNone = State.From([Mature("oak3"), Mature("birch7")]);

        Assert.True(withAscending.Equals(withDescending));
        Assert.True(withAscending.Equals(withNone));
        Assert.Equal(withAscending.GetHashCode(), withDescending.GetHashCode());
        Assert.Equal(withAscending.GetHashCode(), withNone.GetHashCode());
    }

    [Fact]
    public void GroundFastPath_NeverInvokesTheComparer()
    {
        var state = State.From([Mature("oak3")], defaultOrdering: new ThrowingComparer());

        var matches = state.Match(Mature("oak3"), Substitution.Empty).ToList();

        var match = Assert.Single(matches);
        Assert.Equal(Mature("oak3"), match.Fact);
    }

    [Fact]
    public void GroundFastPath_AbsentFact_NeverInvokesTheComparer()
    {
        var state = State.From([Mature("birch7")], defaultOrdering: new ThrowingComparer());

        var matches = state.Match(Mature("oak3"), Substitution.Empty, new ThrowingComparer()).ToList();

        Assert.Empty(matches);
    }
}