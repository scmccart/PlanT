using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Planning;

public class HeuristicsTests
{
    private static GroundFact Mature(string tree) => new("mature", Constant.Of(tree));

    private static readonly GroundFact HasAxe = new("hasAxe");

    [Fact]
    public void UnsatisfiedConditionCount_AllConditionsMatchInitialState_ReturnsZero()
    {
        var state = State.From([Mature("oak3"), HasAxe]);
        Fact[] open = [Mature("oak3"), HasAxe];

        var h = Heuristics.UnsatisfiedConditionCount(open, Substitution.Empty, state);

        Assert.Equal(0, h);
    }

    [Fact]
    public void UnsatisfiedConditionCount_NoConditionMatches_ReturnsFullCount()
    {
        var state = State.Empty;
        Fact[] open = [Mature("oak3"), HasAxe];

        var h = Heuristics.UnsatisfiedConditionCount(open, Substitution.Empty, state);

        Assert.Equal(2, h);
    }

    [Fact]
    public void UnsatisfiedConditionCount_MixOfMatchedAndUnmatched_CountsOnlyUnmatched()
    {
        var state = State.From([Mature("oak3")]);
        Fact[] open = [Mature("oak3"), HasAxe];

        var h = Heuristics.UnsatisfiedConditionCount(open, Substitution.Empty, state);

        Assert.Equal(1, h);
    }

    [Fact]
    public void UnsatisfiedConditionCount_VariableConditionBoundToPresentFact_CountsAsSatisfied()
    {
        // A condition need not be ground: state.Match applies the substitution first, so a
        // variable bound to a value the state actually has counts as satisfiable.
        var state = State.From([Mature("oak3")]);
        var tree = new Variable("tree");
        var bindings = Substitution.Empty.Bind(tree, Constant.Of("oak3"));
        Fact[] open = [new Fact("mature", tree)];

        var h = Heuristics.UnsatisfiedConditionCount(open, bindings, state);

        Assert.Equal(0, h);
    }

    [Fact]
    public void UnsatisfiedConditionCount_VariableConditionBoundToAbsentFact_CountsAsUnsatisfied()
    {
        var state = State.From([Mature("oak3")]);
        var tree = new Variable("tree");
        var bindings = Substitution.Empty.Bind(tree, Constant.Of("birch7"));
        Fact[] open = [new Fact("mature", tree)];

        var h = Heuristics.UnsatisfiedConditionCount(open, bindings, state);

        Assert.Equal(1, h);
    }

    [Fact]
    public void UnsatisfiedConditionCount_EmptyOpenConditions_ReturnsZero()
    {
        var h = Heuristics.UnsatisfiedConditionCount([], Substitution.Empty, State.Empty);

        Assert.Equal(0, h);
    }

    [Fact]
    public void UnsatisfiedConditionCount_NullOpenConditions_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => Heuristics.UnsatisfiedConditionCount(null!, Substitution.Empty, State.Empty));
    }

    [Fact]
    public void UnsatisfiedConditionCount_NullBindings_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => Heuristics.UnsatisfiedConditionCount([], null!, State.Empty));
    }

    [Fact]
    public void UnsatisfiedConditionCount_NullInitialState_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => Heuristics.UnsatisfiedConditionCount([], Substitution.Empty, null!));
    }
}