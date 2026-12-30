using Planter.Goals;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Goals;

public class GoalTests
{
    private static GroundFact Mature(string tree) => new("mature", Constant.Of(tree));

    private static GroundFact Log(string tree) => new("log", Constant.Of(tree));

    private static GroundFact Felled(string tree) => new("felled", Constant.Of(tree));

    private static readonly GroundFact AxeAvailable = new("axeAvailable");

    private static Fact MaturePattern(Variable tree) => new("mature", tree);

    private static Fact LogPattern(Variable tree) => new("log", tree);

    private static Fact FelledPattern(Variable tree) => new("felled", tree);

    [Fact]
    public void GroundGoal_AllConditionsPresent_IsSatisfied()
    {
        var state = State.From([Mature("oak3"), AxeAvailable]);
        var goal = Goal.Of(Mature("oak3"), AxeAvailable);

        var satisfied = goal.IsSatisfiedBy(state, out var bindings);

        Assert.True(satisfied);
        Assert.Equal(Substitution.Empty, bindings);
    }

    [Fact]
    public void GroundGoal_OneConditionAbsent_IsNotSatisfied()
    {
        var state = State.From([Mature("oak3")]);
        var goal = Goal.Of(Mature("oak3"), AxeAvailable);

        var satisfied = goal.IsSatisfiedBy(state, out var bindings);

        Assert.False(satisfied);
        Assert.Null(bindings);
        Assert.Empty(goal.Satisfy(state));
    }

    [Fact]
    public void ExistentialGoal_BindsMatchingVariable_BackToTheCaller()
    {
        var state = State.From([Log("oak3")]);
        var x = new Variable("x");
        var goal = Goal.Of(LogPattern(x));

        var satisfied = goal.IsSatisfiedBy(state, out var bindings);

        Assert.True(satisfied);
        Assert.Equal(Constant.Of("oak3"), bindings!.Walk(x));
    }

    [Fact]
    public void SharedVariableAcrossConditions_RequiresOneConsistentObject_AndFailsOtherwise()
    {
        var state = State.From([Log("oak3"), Felled("birch7")]);
        var x = new Variable("x");
        var goal = Goal.Of(LogPattern(x), FelledPattern(x));

        var satisfied = goal.IsSatisfiedBy(state, out var bindings);

        Assert.False(satisfied);
        Assert.Null(bindings);
        Assert.Empty(goal.Satisfy(state));
    }

    [Fact]
    public void SharedVariableAcrossConditions_SatisfiedWhenOneObjectMeetsBoth()
    {
        var state = State.From([Log("oak3"), Felled("oak3"), Felled("birch7")]);
        var x = new Variable("x");
        var goal = Goal.Of(LogPattern(x), FelledPattern(x));

        var satisfied = goal.IsSatisfiedBy(state, out var bindings);

        Assert.True(satisfied);
        Assert.Equal(Constant.Of("oak3"), bindings!.Walk(x));
    }

    [Fact]
    public void MultipleSolutions_AreEnumeratedExactly()
    {
        var state = State.From([Mature("oak3"), Mature("birch7")]);
        var t = new Variable("t");
        var goal = Goal.Of(MaturePattern(t));

        var solutions = goal.Satisfy(state).ToList();

        Assert.Equal(2, solutions.Count);
        Assert.Contains(solutions, s => s.Walk(t).Equals(Constant.Of("oak3")));
        Assert.Contains(solutions, s => s.Walk(t).Equals(Constant.Of("birch7")));
    }

    [Fact]
    public void EmptyGoal_IsTriviallySatisfied_WithEmptyBindings()
    {
        var state = State.From([Mature("oak3")]);
        var goal = Goal.Of();

        var solution = Assert.Single(goal.Satisfy(state));
        Assert.Equal(Substitution.Empty, solution);

        var satisfied = goal.IsSatisfiedBy(state, out var bindings);
        Assert.True(satisfied);
        Assert.Equal(Substitution.Empty, bindings);
    }

    [Fact]
    public void UnsatisfiedGoal_YieldsEmptyEnumeration()
    {
        var state = State.From([Mature("oak3")]);
        var goal = Goal.Of(AxeAvailable);

        Assert.Empty(goal.Satisfy(state));
    }

    [Fact]
    public void Of_NullConditionsArray_Throws()
    {
        Assert.Throws<ArgumentNullException>(static () => Goal.Of(null!));
    }

    [Fact]
    public void Of_NullConditionElement_Throws()
    {
        Assert.Throws<ArgumentException>(static () => Goal.Of(Mature("oak3"), null!));
    }

    [Fact]
    public void Satisfy_NullState_Throws()
    {
        var goal = Goal.Of(AxeAvailable);

        Assert.Throws<ArgumentNullException>(() => goal.Satisfy(null!).ToList());
    }

    [Fact]
    public void Laziness_PullingFirstSolution_DoesNotEnumerateTheFullCrossProduct()
    {
        // log/1 has 2 candidates, mature/1 has 3; the full cross product is 6 solutions, but
        // every candidate at every depth unifies successfully (no shared variable to fail on),
        // so pulling only the first overall solution touches exactly one candidate per condition:
        // one from log/1's bucket, then one from mature/1's bucket, and stops there.
        var state = State.From([Log("oak3"), Log("birch7"), Mature("oak3"), Mature("birch7"), Mature("cedar1")]);
        var x = new Variable("x");
        var y = new Variable("y");
        var goal = Goal.Of(LogPattern(x), MaturePattern(y));
        var counter = 0;

        var first = goal.Satisfy(state, () => counter++).First();

        Assert.Equal(2, counter);
        Assert.True(first.TryGetBinding(x, out _));
        Assert.True(first.TryGetBinding(y, out _));
    }

    [Fact]
    public void CrossConditionOrdering_EarlyGroundFailure_ShortCircuitsLaterConditions()
    {
        // axeAvailable is ground and absent, so it fails via State.Match's ground fast path,
        // which never invokes the candidate counter. mature/1's 3-fact bucket would register a
        // non-zero count if it were ever reached; the counter staying at 0 proves it never is.
        var state = State.From([Mature("oak3"), Mature("birch7"), Mature("cedar1")]);
        var t = new Variable("t");
        var goal = Goal.Of(AxeAvailable, MaturePattern(t));
        var counter = 0;

        var solutions = goal.Satisfy(state, () => counter++).ToList();

        Assert.Empty(solutions);
        Assert.Equal(0, counter);
    }

    [Fact]
    public void EqualConditions_BuiltSeparately_AreEqualWithSameHash()
    {
        var a = Goal.Of(Mature("oak3"), AxeAvailable);
        var b = Goal.Of(Mature("oak3"), AxeAvailable);

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a == b);
    }

    [Fact]
    public void DifferentConditions_AreNotEqual()
    {
        var a = Goal.Of(Mature("oak3"));
        var b = Goal.Of(Mature("birch7"));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void DifferentConditionCount_AreNotEqual()
    {
        var a = Goal.Of(Mature("oak3"));
        var b = Goal.Of(Mature("oak3"), AxeAvailable);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void SameConditionsDifferentOrder_AreNotEqual()
    {
        var a = Goal.Of(Mature("oak3"), AxeAvailable);
        var b = Goal.Of(AxeAvailable, Mature("oak3"));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void EmptyGoals_AreEqual()
    {
        Assert.Equal(Goal.Of(), Goal.Of());
    }
}