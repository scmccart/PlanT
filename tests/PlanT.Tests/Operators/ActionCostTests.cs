using PlanT.Operators;
using PlanT.States;
using PlanT.Unification;

using Xunit;

namespace PlanT.Tests.Operators;

public class ActionCostTests
{
    [Fact]
    public void StaticCost_Evaluate_ReturnsItsValueRegardlessOfInputs()
    {
        var cost = new StaticCost(new Cost(4));

        var evaluated = cost.Evaluate(Substitution.Empty, State.Empty);

        Assert.Equal(new Cost(4), evaluated);
    }

    [Fact]
    public void ComputedCost_Evaluate_ReceivesExactBindingsAndStatePassedIn()
    {
        var bindings = Substitution.Empty;
        var state = State.Empty;
        Substitution? receivedBindings = null;
        State? receivedState = null;

        var cost = new ComputedCost((b, s) =>
        {
            receivedBindings = b;
            receivedState = s;
            return new Cost(1);
        });

        cost.Evaluate(bindings, state);

        Assert.Same(bindings, receivedBindings);
        Assert.Same(state, receivedState);
    }

    [Fact]
    public void ComputedCost_HostFunctionConstructsNegativeCost_ThrowsFromWithinTheFunction()
    {
        var cost = new ComputedCost((_, _) => new Cost(-1));

        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => cost.Evaluate(Substitution.Empty, State.Empty));

        Assert.Contains("non-negative", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ComputedCost_HostFunctionThrowsItsOwnException_PropagatesUnwrapped()
    {
        var cost = new ComputedCost((_, _) => throw new InvalidOperationException("host boom"));

        var exception = Assert.Throws<InvalidOperationException>(
            () => cost.Evaluate(Substitution.Empty, State.Empty));

        Assert.Equal("host boom", exception.Message);
    }

    [Fact]
    public void StaticCost_Zero_IsLegal()
    {
        var cost = new StaticCost(new Cost(0));

        Assert.Equal(new Cost(0), cost.Evaluate(Substitution.Empty, State.Empty));
    }

    [Fact]
    public void ComputedCost_Zero_IsLegal()
    {
        var cost = new ComputedCost((_, _) => new Cost(0));

        Assert.Equal(new Cost(0), cost.Evaluate(Substitution.Empty, State.Empty));
    }
}