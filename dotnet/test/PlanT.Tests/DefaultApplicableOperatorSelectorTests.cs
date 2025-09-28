using System.Collections;
using System.Collections.Immutable;

using static PlanT.Tests.KettleModel;

namespace PlanT.Tests;

public class DefaultApplicableOperatorSelectorTests
{
    [Fact]
    public void GetApplicableOperators_ReturnsGroundOperatorsSatisfiedByState()
    {
        var state = CreateState(
            Kettle(KettleState.Empty, "kettle1"),
            Burner(BurnerState.On, "burner1"));

        var operators = ImmutableArray.Create(
            Fill("kettle1"),
            Boil("kettle1", "burner1"),
            Light("burner1"));

        var selector = new DefaultApplicableOperatorSelector(operators);

        var applicable = selector.GetApplicableOperators(state, CancellationToken.None).ToList();

        applicable.ShouldBe([operators[0]]);
    }

    [Fact]
    public void GetApplicableOperators_InstantiatesVariableOperatorsUsingBindings()
    {
        var state = CreateState(
            Kettle(KettleState.Empty, "kettle1"),
            Kettle(KettleState.Empty, "kettle2"));

        var kettleVar = new Variable<string>("KETTLE");

        var variableOperator = new Operator(
            "FillAny",
            [new KettlePattern(KettleState.Empty, kettleVar)],
            [new KettlePattern(KettleState.Filled, kettleVar)],
            [new KettlePattern(KettleState.Empty, kettleVar)]);

        var selector = new DefaultApplicableOperatorSelector(ImmutableArray.Create(variableOperator));

        var applicable = selector.GetApplicableOperators(state, CancellationToken.None).ToList();

        applicable.Count.ShouldBe(2);
        applicable.ShouldAllBe(op => op.IsGround);

        var groundPreconditions = applicable
            .Select(op => op.ConcretePreconditions.Single())
            .ToList();

        groundPreconditions.ShouldContain(Kettle(KettleState.Empty, "kettle1"));
        groundPreconditions.ShouldContain(Kettle(KettleState.Empty, "kettle2"));
    }

    [Fact]
    public void GetApplicableOperators_ThrowsWhenCancellationRequested()
    {
        var state = CreateState(Kettle(KettleState.Empty, "kettle1"));
        var selector = new DefaultApplicableOperatorSelector(ImmutableArray.Create(Fill("kettle1")));

        using var cts = new CancellationTokenSource();

        var applicable = selector.GetApplicableOperators(state, cts.Token);

        cts.Cancel();

        Should.Throw<OperationCanceledException>(() => applicable.ToList());
    }

    private static State CreateState(params IStructuralEquatable[] facts) => new(facts);
}