using System.Collections;

namespace PlanT;

internal sealed class DefaultGoalEvaluator : IGoalEvaluator
{
    public bool AreGoalsSatisfied(State state, IEnumerable<IStructuralEquatable> goals) => state.Satisfies(goals);
}