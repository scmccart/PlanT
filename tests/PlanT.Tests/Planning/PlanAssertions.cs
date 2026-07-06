using PlanT.Plans;
using PlanT.States;

using Xunit;

namespace PlanT.Tests.Planning;

/// <summary>
/// Epic 04's shared plan-soundness check: folds <see cref="State.Apply"/> across a returned
/// plan's steps from the initial state, asserting each step's preconditions hold immediately
/// before it applies and that the plan's own goal holds once every step has — the epic's
/// "provably reaches a satisfying state" story as an executable check, applied uniformly across
/// every planner test file rather than duplicated per file. Epic 05's <c>Simulate</c> is expected
/// to replace this method's body with a call to the real simulator once it exists.
/// </summary>
internal static class PlanAssertions
{
    public static void AssertPlanIsSound(State initialState, Plan plan)
    {
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(plan);

        var state = initialState;
        foreach (var step in plan.Steps)
        {
            Assert.All(step.Preconditions, fact => Assert.True(
                state.Contains(fact), $"Precondition '{fact}' of step '{step}' did not hold before it applied."));
            state = state.Apply(step.DeleteList, step.AddList);
        }

        Assert.True(plan.Goal.IsSatisfiedBy(state, out _), "The plan's goal did not hold in the final state.");
    }
}