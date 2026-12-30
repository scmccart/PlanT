using System.Collections.Immutable;
using System.Linq;

using Planter.Terms;

namespace Planter.Planning;

/// <summary>
/// One thing the search did, delivered to <see cref="PlannerOptions.Observer"/>: exactly
/// <see cref="PassStarted"/>, <see cref="NodeCreated"/>, <see cref="NodeExpanded"/>,
/// <see cref="ConditionSelected"/>, <see cref="CandidateRejected"/>,
/// <see cref="SolutionAccepted"/>, or <see cref="SolutionSkipped"/>. Closed via a private-protected constructor so the hierarchy
/// cannot be extended outside this assembly.
/// </summary>
/// <remarks>
/// <b>Later minor versions may add kinds.</b> A host must ignore the ones it does not know: give a
/// <see langword="switch"/> over events a default arm that does nothing, never one that throws.
/// <para/>
/// A <c>Node</c> is an identifier unique within one planning call; the first root is 0. Facts carry the
/// bindings of the node the event says they belong to, so an unbound variable shows as a
/// <see cref="Variable"/>. A renamed variable's <see cref="Variable.Generation"/> differs between
/// calls. The events and their order are defined by "Search Observation" in
/// docs/designs/planner.md.
/// </remarks>
public abstract record SearchEvent
{
    private protected SearchEvent()
    {
    }
}

/// <summary>
/// The search starts again from the goal, in a pass that may revisit more selections. The pass's
/// root follows. The first pass is not announced.
/// </summary>
/// <param name="MaxRevisits">The most alternatives a path may take in this pass; <see langword="null"/> for no limit.</param>
/// <param name="Iterations">The most nodes this pass may expand; <see langword="null"/> for no limit.</param>
public sealed record PassStarted(int? MaxRevisits, int? Iterations) : SearchEvent;

/// <summary>A node joined the open list. The search's first event is this one, for the root.</summary>
public sealed record NodeCreated : SearchEvent
{
    /// <summary>The new node.</summary>
    public long Node { get; }

    /// <summary>The node it was reached from, always reported earlier; <see langword="null"/> only on a pass's root.</summary>
    public long? Parent { get; }

    /// <summary>How it was reached from <see cref="Parent"/>; <see langword="null"/> only on a pass's root.</summary>
    public SearchMove? Move { get; }

    /// <summary>
    /// The conditions still open, under the node's bindings and in the node's own order, which for
    /// the root is the goal's.
    /// </summary>
    public ImmutableArray<Fact> Open { get; }

    /// <summary>The cost of the partial plan so far.</summary>
    public double G { get; }

    /// <summary>The value <see cref="BackwardStrategy.Heuristic"/> gave; the node's priority is <c>G + H</c>.</summary>
    public double H { get; }

    /// <summary>The number of steps in the partial plan.</summary>
    public int PlanLength { get; }

    /// <summary>Constructs the event.</summary>
    /// <param name="node">The new node.</param>
    /// <param name="parent">The node it was reached from; <see langword="null"/> exactly when <paramref name="move"/> is.</param>
    /// <param name="move">How it was reached; <see langword="null"/> exactly when <paramref name="parent"/> is.</param>
    /// <param name="open">The conditions still open, under the node's bindings.</param>
    /// <param name="g">The cost of the partial plan so far.</param>
    /// <param name="h">The heuristic's value for the node.</param>
    /// <param name="planLength">The number of steps in the partial plan.</param>
    /// <exception cref="ArgumentException">Only one of <paramref name="parent"/> and <paramref name="move"/> is given.</exception>
    public NodeCreated(
        long node, long? parent, SearchMove? move, IEnumerable<Fact> open, double g, double h, int planLength)
    {
        ArgumentNullException.ThrowIfNull(open);

        if (parent is null != move is null)
        {
            throw new ArgumentException(
                "A node has both a parent and a move, or, for the root, neither.", nameof(move));
        }

        Node = node;
        Parent = parent;
        Move = move;
        Open = open.ToImmutableArray();
        G = g;
        H = h;
        PlanLength = planLength;
    }

    /// <summary>Structural equality across every field.</summary>
    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise (see
    // Fact.Equals; mirrors PlanStep.Equals), so Open is compared by SequenceEqual here instead of
    // relying on the compiler-synthesized record equality.
    public bool Equals(NodeCreated? other) =>
        other is not null
        && Node == other.Node
        && Parent == other.Parent
        && Move == other.Move
        && Open.SequenceEqual(other.Open)
        && G.Equals(other.G)
        && H.Equals(other.H)
        && PlanLength == other.PlanLength;

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Node);
        hash.Add(Parent);
        hash.Add(Move);
        foreach (var fact in Open)
        {
            hash.Add(fact);
        }

        hash.Add(G);
        hash.Add(H);
        hash.Add(PlanLength);
        return hash.ToHashCode();
    }
}

/// <summary>
/// A node was taken from the open list. A call delivers exactly
/// <see cref="PlanningDiagnostics.NodesExpanded"/> of these.
/// </summary>
/// <param name="Node">The expanded node.</param>
public sealed record NodeExpanded(long Node) : SearchEvent;

/// <summary>
/// A condition was chosen to work on. The nodes created and the candidates rejected for it follow;
/// if none do, nothing could supply it.
/// </summary>
/// <param name="Node">The node being expanded.</param>
/// <param name="Condition">The chosen condition, under the node's bindings.</param>
/// <param name="Alternative">
/// Whether this is an alternative to the preferred condition. Only operators can supply an
/// alternative.
/// </param>
public sealed record ConditionSelected(long Node, Fact Condition, bool Alternative) : SearchEvent;

/// <summary>
/// A fact or operator matched the selected condition but was discarded before it became a node, so
/// it has no node identifier of its own. An operator can be applied in several ways, and one
/// rejection may stand for several of them that were ruled out together. The others are created or
/// rejected separately, so one operator may be reported more than once for a condition.
/// </summary>
/// <param name="Node">The node being expanded.</param>
/// <param name="Condition">The condition being worked on, under the node's bindings.</param>
/// <param name="Candidate">What was discarded.</param>
/// <param name="Reason">Why: the first check that discarded it.</param>
public sealed record CandidateRejected(
    long Node, Fact Condition, SearchCandidate Candidate, RejectionReason Reason) : SearchEvent;

/// <summary>
/// The node has no open conditions and its plan is about to be returned. Always the last event of a
/// call that searched and found a plan.
/// </summary>
/// <param name="Node">The solution node.</param>
public sealed record SolutionAccepted(long Node) : SearchEvent;

/// <summary>
/// The node has no open conditions, but a step of its plan is not ground (ADR-0005), so the search
/// goes on without it.
/// </summary>
/// <param name="Node">The skipped node.</param>
/// <param name="Ungrounded">The operator and the symbol that could not be grounded.</param>
public sealed record SolutionSkipped(long Node, UngroundedStep Ungrounded) : SearchEvent;