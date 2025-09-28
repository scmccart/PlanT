using System.Collections;
using System.Collections.Generic;

namespace PlanT;

/// <summary>
/// Defines a strategy that evaluates whether a planning state satisfies a set of goals.
/// </summary>
internal interface IGoalEvaluator
{
    /// <summary>
    /// Determines whether the goals are satisfied for the provided state.
    /// </summary>
    /// <param name="state">The state to evaluate.</param>
    /// <param name="goals">The collection of goals.</param>
    /// <returns><see langword="true"/> when goals are satisfied.</returns>
    bool AreGoalsSatisfied(State state, IEnumerable<IStructuralEquatable> goals);
}