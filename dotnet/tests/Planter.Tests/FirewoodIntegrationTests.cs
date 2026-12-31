using Planter.Goals;
using Planter.Operators;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;
using Planter.Unification;

using Xunit;

namespace Planter.Tests;

/// <summary>
/// End-to-end exercise of <see cref="FirewoodDomain"/> — the planner design's worked-trace
/// domain — through every Epic 03 surface at once: schema registration, goal satisfaction against
/// the initial state, standardize-apart, and both <see cref="ActionCost"/> forms. This is the
/// fixture Epic 04's planner tests will grow from, so every assertion here exercises the fixture
/// the way a planner test eventually will, rather than re-testing Epic 03's unit-level rules.
/// </summary>
public class FirewoodIntegrationTests
{
    [Fact]
    public void Schemas_RegisterThroughSchemaSet_AndResolveByNameAndArity()
    {
        var schemas = FirewoodDomain.Schemas;

        Assert.Equal(3, schemas.Schemas.Count);
        Assert.Same(FirewoodDomain.GetAxe, schemas["GetAxe", 0]);
        Assert.Same(FirewoodDomain.ChopLog, schemas["ChopLog", 1]);
        Assert.Same(FirewoodDomain.MakeFirewood, schemas["MakeFirewood", 1]);
    }

    [Fact]
    public void Goal_AlreadyHeldFactsInTheInitialState_IsSatisfied()
    {
        var goal = Goal.Of(FirewoodDomain.AxeAvailable, FirewoodDomain.MatureOak);

        var satisfied = goal.IsSatisfiedBy(FirewoodDomain.InitialState, out var bindings);

        Assert.True(satisfied);
        Assert.Equal(Substitution.Empty, bindings);
    }

    [Fact]
    public void Goal_HasFirewood_IsNotYetSatisfiedByTheInitialState()
    {
        // hasFirewood is the schemas' ultimate add effect (via MakeFirewood) — it cannot be true
        // of the raw initial facts alone, exactly why the worked trace needs a three-step plan.
        var goal = Goal.Of(new Fact("hasFirewood"));

        var satisfied = goal.IsSatisfiedBy(FirewoodDomain.InitialState, out var bindings);

        Assert.False(satisfied);
        Assert.Null(bindings);
        Assert.Empty(goal.Satisfy(FirewoodDomain.InitialState));
    }

    [Fact]
    public void StandardizeApart_ChopLog_PreservesWithinCopySharing_OriginalUnchanged_AndTwoCopiesShareNothing()
    {
        var copyA = FirewoodDomain.ChopLog.StandardizeApart();
        var copyB = FirewoodDomain.ChopLog.StandardizeApart();

        var preconditionTree = (Variable)((Fact)copyA.Preconditions[0]).Arguments[0];
        var addLogTree = (Variable)copyA.PlainAdds[0].Arguments[0];
        var addFelledTree = (Variable)copyA.PlainAdds[1].Arguments[0];
        var deleteTree = (Variable)((Fact)copyA.DeleteList[0]).Arguments[0];

        Assert.Equal(preconditionTree, copyA.Parameters[0]);
        Assert.Equal(preconditionTree, addLogTree);
        Assert.Equal(preconditionTree, addFelledTree);
        Assert.Equal(preconditionTree, deleteTree);

        Assert.NotEqual(copyA.Parameters[0], copyB.Parameters[0]);
        Assert.NotEqual(copyA.Parameters[0], FirewoodDomain.ChopLog.Parameters[0]);
        Assert.Equal(0, FirewoodDomain.ChopLog.Parameters[0].Generation);
    }

    [Fact]
    public void StaticCost_ChopLog_EvaluatesToTheWorkedTraceValue()
    {
        var cost = FirewoodDomain.ChopLog.Cost.Evaluate(new StepArguments([]), FirewoodDomain.InitialState);

        Assert.Equal(new Cost(4), cost);
    }

    [Fact]
    public void ComputedCost_EvaluatedAgainstTheFixturesStateAndStepArguments_ReceivesExactlyThem()
    {
        var tree = new Variable("t");
        var arguments = new StepArguments([(tree, Constant.Of("oak3"))]);

        StepArguments? receivedArguments = null;
        State? receivedState = null;
        var computed = new ComputedCost((a, s) =>
        {
            receivedArguments = a;
            receivedState = s;
            return new Cost(3);
        });

        var cost = computed.Evaluate(arguments, FirewoodDomain.InitialState);

        Assert.Same(arguments, receivedArguments);
        Assert.Same(FirewoodDomain.InitialState, receivedState);
        Assert.Equal(new Cost(3), cost);
    }
}