using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.States;

public class StateMatchTests
{
    private static GroundFact Mature(string tree) => new("mature", Constant.Of(tree));

    private static GroundFact Log(string tree) => new("log", Constant.Of(tree));

    private static GroundFact Felled(string tree) => new("felled", Constant.Of(tree));

    private static readonly GroundFact AxeAvailable = new("axeAvailable");

    private static Fact MaturePattern(Variable tree) => new("mature", tree);

    private static Fact LogPattern(Variable tree) => new("log", tree);

    private static Fact FelledPattern(Variable tree) => new("felled", tree);

    [Fact]
    public void MultiMatch_YieldsEveryMatchWithCorrectBindings()
    {
        var state = State.From([Mature("oak3"), Mature("birch7"), Log("oak3")]);
        var tree = new Variable("tree");

        var matches = state.Match(MaturePattern(tree), Substitution.Empty).ToList();

        Assert.Equal(2, matches.Count);
        Assert.Contains(matches, m => m.Fact.Equals(Mature("oak3")) && m.Bindings.Walk(tree).Equals(Constant.Of("oak3")));
        Assert.Contains(matches, m => m.Fact.Equals(Mature("birch7")) && m.Bindings.Walk(tree).Equals(Constant.Of("birch7")));
    }

    [Fact]
    public void MultiMatch_ExtendsInputSubstitution_WithoutMutatingIt()
    {
        var state = State.From([Mature("oak3"), Mature("birch7")]);
        var tree = new Variable("tree");
        var input = Substitution.Empty;

        var matches = state.Match(MaturePattern(tree), input).ToList();

        Assert.Equal(2, matches.Count);
        foreach (var match in matches)
        {
            Assert.Equal(0, input.Count);
            Assert.True(match.Bindings.Count > input.Count);
            Assert.True(match.Bindings.TryGetBinding(tree, out _));
        }
    }

    [Fact]
    public void ConjunctiveConsistency_BindingsFromOneMatchConstrainTheNext()
    {
        var state = State.From([Log("oak3"), Log("birch7"), Felled("oak3")]);
        var x = new Variable("x");

        var results = new List<(GroundFact Log, GroundFact? Felled)>();
        foreach (var logMatch in state.Match(LogPattern(x), Substitution.Empty))
        {
            var felledMatches = state.Match(FelledPattern(x), logMatch.Bindings).ToList();
            foreach (var felledMatch in felledMatches)
            {
                results.Add((logMatch.Fact, felledMatch.Fact));
            }

            if (felledMatches.Count == 0)
            {
                results.Add((logMatch.Fact, null));
            }
        }

        Assert.Equal(2, results.Count);
        Assert.Contains(results, r => r.Log.Equals(Log("oak3")) && r.Felled is not null && r.Felled.Equals(Felled("oak3")));
        Assert.Contains(results, r => r.Log.Equals(Log("birch7")) && r.Felled is null);
    }

    [Fact]
    public void GroundPattern_Present_YieldsExactlyOneMatch_WithSameSubstitutionInstance()
    {
        var state = State.From([Mature("oak3"), AxeAvailable]);
        var input = Substitution.Empty;
        var counter = 0;

        var matches = state.Match(Mature("oak3"), input, () => counter++).ToList();

        var match = Assert.Single(matches);
        Assert.Equal(Mature("oak3"), match.Fact);
        Assert.Same(input, match.Bindings);
        Assert.Equal(0, counter);
    }

    [Fact]
    public void GroundPattern_Absent_YieldsNothing_AndTouchesNoCandidates()
    {
        var state = State.From([AxeAvailable]);
        var counter = 0;

        var matches = state.Match(Mature("oak3"), Substitution.Empty, () => counter++).ToList();

        Assert.Empty(matches);
        Assert.Equal(0, counter);
    }

    [Fact]
    public void AbsentFunctorArity_YieldsNothing_WithoutAnyWork()
    {
        var state = State.From([Mature("oak3")]);
        var tree = new Variable("tree");
        var counter = 0;

        var matches = state.Match(new Fact("at", tree, tree), Substitution.Empty, () => counter++).ToList();

        Assert.Empty(matches);
        Assert.Equal(0, counter);
    }

    [Fact]
    public void Laziness_FirstMatchConsumption_StopsAfterOneCandidate()
    {
        // All three candidates in the mature/1 bucket match the pattern, so whichever candidate the
        // unordered set enumerates first succeeds immediately — First() then stops the iterator
        // before any further candidate is touched. This makes the assertion (counter == 1) true
        // regardless of the set's internal enumeration order, unlike asserting on *which* fact
        // matched first.
        var state = State.From([Mature("oak3"), Mature("birch7"), Mature("cedar1")]);
        var tree = new Variable("tree");
        var counter = 0;

        var first = state.Match(MaturePattern(tree), Substitution.Empty, () => counter++).First();

        Assert.Equal(1, counter);
        Assert.True(first.Bindings.TryGetBinding(tree, out _));
    }

    [Fact]
    public void IndexDiscipline_OnlyTheMatchingBucketIsEnumerated()
    {
        var state = State.From([
            Mature("oak3"),
            Mature("birch7"),
            Log("cedar1"),
            Felled("cedar1"),
            AxeAvailable,
        ]);
        var tree = new Variable("tree");
        var counter = 0;

        var matches = state.Match(MaturePattern(tree), Substitution.Empty, () => counter++).ToList();

        Assert.Equal(2, matches.Count);
        Assert.Equal(2, counter); // mature/1 bucket size, not the 5 total facts in the state.
    }

    [Fact]
    public void RepeatedVariablePattern_OnlyMatchesFactsWithEqualArguments()
    {
        var equalArgs = new GroundFact("at", Constant.Of("camp"), Constant.Of("camp"));
        var unequalArgs = new GroundFact("at", Constant.Of("agent"), Constant.Of("camp"));
        var state = State.From([equalArgs, unequalArgs]);
        var x = new Variable("x");

        var matches = state.Match(new Fact("at", x, x), Substitution.Empty).ToList();

        var match = Assert.Single(matches);
        Assert.Equal(equalArgs, match.Fact);
        Assert.Equal(Constant.Of("camp"), match.Bindings.Walk(x));
    }
}