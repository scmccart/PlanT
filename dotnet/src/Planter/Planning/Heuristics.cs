using System.Linq;

using Planter.States;
using Planter.Terms;
using Planter.Unification;

namespace Planter.Planning;

/// <summary>Host-selectable <see cref="PlanningHeuristic"/> implementations.</summary>
public static class Heuristics
{
    /// <summary>
    /// The documented default heuristic: counts the open conditions for which
    /// <paramref name="initialState"/> has no match at all (<c>!initialState.Match(condition,
    /// bindings).Any()</c>) — a condition already resolvable against the initial state costs
    /// nothing further, one that isn't costs at least one operator.
    /// </summary>
    /// <remarks>
    /// Not admissible when a single operator's add list achieves more than one open condition at
    /// once: this count then overestimates the operators actually needed, so A* using it may
    /// return a plan that is near-optimal rather than strictly cheapest. It remains sound — the
    /// clobber check and resolve/regress legality never depend on <c>h</c> — only the search
    /// order and, in that specific case, optimality are affected.
    /// </remarks>
    public static double UnsatisfiedConditionCount(
        IReadOnlyCollection<Fact> openConditions, Substitution bindings, State initialState)
    {
        ArgumentNullException.ThrowIfNull(openConditions);
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(initialState);

        // Only whether a match exists matters, so the state's default ordering is not applied.
        return openConditions.Count(condition => !initialState.MatchUnordered(condition, bindings).Any());
    }
}