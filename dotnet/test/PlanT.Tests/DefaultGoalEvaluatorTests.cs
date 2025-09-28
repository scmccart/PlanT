using System.Collections;

using static PlanT.Tests.KettleModel;

namespace PlanT.Tests;

public class DefaultGoalEvaluatorTests
{
    [Fact]
    public void AreGoalsSatisfied_ReturnsTrue_WhenAllGoalsMatchState()
    {
        var state = CreateState(
            Kettle(KettleState.Filled, "kettle1"),
            Burner(BurnerState.On, "burner1"));

        var goals = new IStructuralEquatable[]
        {
            Kettle(KettleState.Filled, "kettle1"),
            Burner(BurnerState.On, "burner1")
        };

        var evaluator = new DefaultGoalEvaluator();

        evaluator.AreGoalsSatisfied(state, goals).ShouldBeTrue();
    }

    [Fact]
    public void AreGoalsSatisfied_ReturnsFalse_WhenAnyGoalMissing()
    {
        var state = CreateState(Kettle(KettleState.Empty, "kettle1"));

        var goals = new IStructuralEquatable[]
        {
            Kettle(KettleState.Filled, "kettle1"),
            Burner(BurnerState.On, "burner1")
        };

        var evaluator = new DefaultGoalEvaluator();

        evaluator.AreGoalsSatisfied(state, goals).ShouldBeFalse();
    }

    private static State CreateState(params IStructuralEquatable[] facts) => new(facts);
}