using Planter.States;

namespace Planter.Plans;

/// <summary>
/// Why <see cref="Plan.Validate(State)"/> found a plan no longer executable against a current
/// state. Both kinds are answers, not errors — see <see cref="PlanValidity"/>.
/// </summary>
public enum PlanInvalidityKind
{
    /// <summary>A step's ground preconditions no longer all hold in the state reached so far.</summary>
    PreconditionsNotMet,

    /// <summary>
    /// Every step executed cleanly, but the plan's own <see cref="Plan.Goal"/> does not hold in
    /// the final simulated state — a goal condition the planner resolved directly against the
    /// original initial state (protected, never re-established by any step) drifted false in the
    /// current state (design decision 3).
    /// </summary>
    GoalNotSatisfied,
}