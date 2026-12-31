using Planter.Operators;
using Planter.States;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.Operators;

public class ActionCostTests
{
    private static readonly StepArguments NoArguments = new([]);

    // A step with one known argument and one the search has not found yet.
    private static readonly StepArguments HalfKnown =
        new([(new Variable("from"), Constant.Of("home")), (new Variable("to"), null)]);

    [Fact]
    public void StaticCost_Evaluate_ReturnsItsValueRegardlessOfInputs()
    {
        var cost = new StaticCost(new Cost(4));

        var evaluated = cost.Evaluate(NoArguments, State.Empty);

        Assert.Equal(new Cost(4), evaluated);
    }

    [Fact]
    public void ComputedCost_Evaluate_ReceivesExactArgumentsAndStatePassedIn()
    {
        var state = State.Empty;
        StepArguments? receivedArguments = null;
        State? receivedState = null;

        var cost = new ComputedCost((a, s) =>
        {
            receivedArguments = a;
            receivedState = s;
            return new Cost(1);
        });

        cost.Evaluate(HalfKnown, state);

        Assert.Same(HalfKnown, receivedArguments);
        Assert.Same(state, receivedState);
    }

    [Fact]
    public void StepArguments_AreFoundByNameAndByPosition()
    {
        var home = new KnownArgument(Constant.Of("home"));

        Assert.Equal(2, HalfKnown.Count);
        Assert.Equal(home, HalfKnown.Get("from"));
        Assert.Equal(home, HalfKnown.At(0));
        Assert.Equal(Constant.Of("home"), HalfKnown.Get("from").KnownValue);
    }

    [Fact]
    public void StepArguments_AnArgumentNotYetKnown_SaysSo()
    {
        Assert.IsType<NotYetKnownArgument>(HalfKnown.Get("to"));
        Assert.IsType<NotYetKnownArgument>(HalfKnown.At(1));
        Assert.Null(HalfKnown.Get("to").KnownValue);
    }

    [Theory]
    [InlineData("form")]
    [InlineData("?from")]
    public void StepArguments_ANameTheOperatorDoesNotHave_SaysSo(string name)
    {
        Assert.IsType<NoSuchParameterArgument>(HalfKnown.Get(name));
        Assert.Null(HalfKnown.Get(name).KnownValue);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(2)]
    public void StepArguments_APositionTheOperatorDoesNotHave_SaysSo(int position)
    {
        Assert.IsType<NoSuchParameterArgument>(HalfKnown.At(position));
    }

    [Fact]
    public void ComputedCost_HostFunctionConstructsNegativeCost_ThrowsFromWithinTheFunction()
    {
        var cost = new ComputedCost((_, _) => new Cost(-1));

        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => cost.Evaluate(NoArguments, State.Empty));

        Assert.Contains("non-negative", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ComputedCost_HostFunctionThrowsItsOwnException_PropagatesUnwrapped()
    {
        var cost = new ComputedCost((_, _) => throw new InvalidOperationException("host boom"));

        var exception = Assert.Throws<InvalidOperationException>(() => cost.Evaluate(NoArguments, State.Empty));

        Assert.Equal("host boom", exception.Message);
    }

    [Fact]
    public void StaticCost_Zero_IsLegal()
    {
        var cost = new StaticCost(new Cost(0));

        Assert.Equal(new Cost(0), cost.Evaluate(NoArguments, State.Empty));
    }

    [Fact]
    public void ComputedCost_Zero_IsLegal()
    {
        var cost = new ComputedCost((_, _) => new Cost(0));

        Assert.Equal(new Cost(0), cost.Evaluate(NoArguments, State.Empty));
    }
}