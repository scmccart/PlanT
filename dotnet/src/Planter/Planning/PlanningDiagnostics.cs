using System.Collections.Immutable;
using System.Linq;

using Planter.Terms;

namespace Planter.Planning;

/// <summary>
/// Search effort and progress from one planning call, attached to both
/// <see cref="PlanningSuccess"/> and <see cref="PlanningFailure"/> — nodes-expanded is needed in
/// machine-readable form for successful calls too, not only failed ones.
/// </summary>
public sealed record PlanningDiagnostics
{
    /// <summary>
    /// How many search nodes were expanded: popped from the open list under the backward strategy,
    /// or had their steps tried under a forward one. A forward strategy does not count a dead end, a
    /// goal state, or a state it reached by a better route.
    /// </summary>
    public int NodesExpanded { get; }

    /// <summary>
    /// How many search nodes were pushed onto the open list, the root included. It is at least
    /// <see cref="NodesExpanded"/> for a search, under the backward strategy it equals the number of
    /// <see cref="NodeCreated"/> events an observer receives, and it never exceeds
    /// <see cref="PlannerOptions.MaxNodesCreated"/>. Zero when the goal already held, because no
    /// search ran, and when a forward strategy failed before it searched.
    /// </summary>
    public int NodesCreated { get; }

    /// <summary>
    /// How many ground steps a forward strategy found that could ever apply, which is the number
    /// <see cref="PlannerOptions.MaxGroundSteps"/> limits. The search then leaves out those that
    /// cannot contribute to the goal. When some operator computes a number, it is the number of steps
    /// the search made. Zero under the backward strategy, when the goal already held,
    /// and when the strategy refused the model.
    /// </summary>
    public int GroundSteps { get; }

    /// <summary>Wall-clock time spent in the search loop, measured via the call's configured <see cref="TimeProvider"/>.</summary>
    public TimeSpan Elapsed { get; }

    /// <summary>
    /// What was still missing where the search came closest. Under the backward strategy it is the
    /// open (not-yet-accounted-for) condition set of the best node seen — lowest heuristic
    /// estimate, ties broken by lowest total cost so far. Under a forward strategy it is the goal
    /// conditions that no fact of the closest state matches, each on its own; the closest state is
    /// the expanded state with the fewest such conditions, the earliest expanded on a tie, or the
    /// start state when none was expanded. It can be empty on a forward failure, when every
    /// condition matches and no one binding serves them all. Empty on success; on failure, the
    /// closer this is to the original goal's conditions, the less progress the search made. When
    /// constructed by <see cref="Planner.Plan"/>, this is reported in the canonical condition order (see
    /// <c>ConditionOrder.CompareConditions</c>), so two goal orders' diagnostics compare identical
    /// even though the returned plan and cost already did.
    /// </summary>
    public ImmutableArray<Fact> ClosestGoalSet { get; }

    /// <summary>
    /// The number of steps in the partial plan built for the node <see cref="ClosestGoalSet"/> was
    /// taken from. On success, <see cref="ClosestGoalSet"/> is empty (the solution node's open set
    /// is empty by definition) and this instead reports the returned plan's own step count — the
    /// solution node is, trivially, the best node the search reached.
    /// </summary>
    public int ClosestPartialPlanLength { get; }

    /// <summary>
    /// Whether any search branch was cut short by <see cref="PlannerOptions.MaxPlanLength"/>. When
    /// <see langword="true"/> alongside <see cref="PlanningFailureKind.SearchExhausted"/>,
    /// exhaustion may be an artifact of the length cap rather than of the search space itself.
    /// </summary>
    public bool PlanLengthBoundPruned { get; }

    /// <summary>Constructs a validated diagnostics snapshot.</summary>
    /// <param name="nodesExpanded">How many search nodes were popped from the open list and expanded; must be non-negative.</param>
    /// <param name="nodesCreated">How many search nodes were pushed onto the open list, the root included; must be non-negative.</param>
    /// <param name="elapsed">Wall-clock time spent in the search loop; must be non-negative.</param>
    /// <param name="closestGoalSet">The open condition set of the best node seen so far.</param>
    /// <param name="closestPartialPlanLength">The step count of the partial plan <paramref name="closestGoalSet"/> was taken from; must be non-negative.</param>
    /// <param name="planLengthBoundPruned">Whether any search branch was cut short by <see cref="PlannerOptions.MaxPlanLength"/>.</param>
    /// <param name="groundSteps">How many ground steps a forward strategy found; must be non-negative.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A count is negative, or <paramref name="elapsed"/> is negative.
    /// </exception>
    public PlanningDiagnostics(
        int nodesExpanded,
        int nodesCreated,
        TimeSpan elapsed,
        IEnumerable<Fact> closestGoalSet,
        int closestPartialPlanLength,
        bool planLengthBoundPruned,
        int groundSteps = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(groundSteps);

        if (nodesExpanded < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(nodesExpanded), nodesExpanded, $"Nodes expanded must be non-negative; got '{nodesExpanded}'.");
        }

        if (nodesCreated < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(nodesCreated), nodesCreated, $"Nodes created must be non-negative; got '{nodesCreated}'.");
        }

        if (elapsed < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(elapsed), elapsed, $"Elapsed must be non-negative; got '{elapsed}'.");
        }

        ArgumentNullException.ThrowIfNull(closestGoalSet);

        if (closestPartialPlanLength < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(closestPartialPlanLength),
                closestPartialPlanLength,
                $"Closest partial plan length must be non-negative; got '{closestPartialPlanLength}'.");
        }

        NodesExpanded = nodesExpanded;
        NodesCreated = nodesCreated;
        GroundSteps = groundSteps;
        Elapsed = elapsed;
        ClosestGoalSet = closestGoalSet.ToImmutableArray();
        ClosestPartialPlanLength = closestPartialPlanLength;
        PlanLengthBoundPruned = planLengthBoundPruned;
    }

    /// <summary>Structural equality across every field.</summary>
    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise (see
    // Fact.Equals; mirrors Plan.Equals), so ClosestGoalSet is compared by SequenceEqual here
    // instead of relying on the compiler-synthesized record equality.
    public bool Equals(PlanningDiagnostics? other) =>
        other is not null
        && NodesExpanded == other.NodesExpanded
        && NodesCreated == other.NodesCreated
        && GroundSteps == other.GroundSteps
        && Elapsed == other.Elapsed
        && ClosestGoalSet.SequenceEqual(other.ClosestGoalSet)
        && ClosestPartialPlanLength == other.ClosestPartialPlanLength
        && PlanLengthBoundPruned == other.PlanLengthBoundPruned;

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(NodesExpanded);
        hash.Add(NodesCreated);
        hash.Add(GroundSteps);
        hash.Add(Elapsed);
        foreach (var fact in ClosestGoalSet)
        {
            hash.Add(fact);
        }

        hash.Add(ClosestPartialPlanLength);
        hash.Add(PlanLengthBoundPruned);
        return hash.ToHashCode();
    }
}