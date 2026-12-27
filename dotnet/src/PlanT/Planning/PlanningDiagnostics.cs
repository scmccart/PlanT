using System.Collections.Immutable;
using System.Linq;

using PlanT.Terms;

namespace PlanT.Planning;

/// <summary>
/// Search effort and progress from one planning call, attached to both
/// <see cref="PlanningSuccess"/> and <see cref="PlanningFailure"/> — nodes-expanded is needed in
/// machine-readable form for successful calls too, not only failed ones.
/// </summary>
public sealed record PlanningDiagnostics
{
    /// <summary>How many search nodes were popped from the open list and expanded.</summary>
    public int NodesExpanded { get; }

    /// <summary>
    /// How many search nodes were pushed onto the open list, the root included. It is at least
    /// <see cref="NodesExpanded"/> for a search, it equals the number of <see cref="NodeCreated"/>
    /// events an observer receives, and it never exceeds <see cref="PlannerOptions.MaxNodesCreated"/>.
    /// Zero when the goal already held, because no search ran.
    /// </summary>
    public int NodesCreated { get; }

    /// <summary>Wall-clock time spent in the search loop, measured via the call's configured <see cref="TimeProvider"/>.</summary>
    public TimeSpan Elapsed { get; }

    /// <summary>
    /// The open (not-yet-accounted-for) condition set of the best node seen — lowest heuristic
    /// estimate, ties broken by lowest total cost so far. Empty on success, since a solution
    /// node's open set is empty by definition; on failure, the closer this is to the original
    /// goal's conditions, the less progress the search made. When constructed by
    /// <see cref="Planner.Plan"/>, this is reported in the canonical condition order (see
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
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="nodesExpanded"/>, <paramref name="nodesCreated"/> or <paramref name="closestPartialPlanLength"/> is negative, or <paramref name="elapsed"/> is negative.
    /// </exception>
    public PlanningDiagnostics(
        int nodesExpanded,
        int nodesCreated,
        TimeSpan elapsed,
        IEnumerable<Fact> closestGoalSet,
        int closestPartialPlanLength,
        bool planLengthBoundPruned)
    {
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