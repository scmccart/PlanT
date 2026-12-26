using PlanT.Terms;

namespace PlanT.Planning;

/// <summary>
/// Per-invocation configuration for a planning call: performance bounds, the search heuristic,
/// candidate ordering, and the time source bounds are measured against. Every member defaults so a
/// host can call the planner with no options at all — see the epic 04 design's Open Question 1:
/// a safety-backstop <see cref="MaxIterations"/>, with <see cref="Timeout"/> and
/// <see cref="MaxPlanLength"/> unbounded until a host opts in.
/// </summary>
public sealed record PlannerOptions
{
    /// <summary>Safety backstop on nodes expanded before the search gives up; <see langword="null"/> means unbounded. Defaults to 20,000.</summary>
    public int? MaxIterations { get; init; } = 20_000;

    /// <summary>Wall-clock budget for the whole call, measured via <see cref="TimeProvider"/>; <see langword="null"/> (the default) means unbounded.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>Maximum steps a candidate plan may reach before its branch is pruned; <see langword="null"/> (the default) means unbounded.</summary>
    public int? MaxPlanLength { get; init; }

    /// <summary>The search-ordering heuristic; defaults to <see cref="Heuristics.UnsatisfiedConditionCount"/>.</summary>
    public PlanningHeuristic Heuristic { get; init; } = Heuristics.UnsatisfiedConditionCount;

    /// <summary>
    /// Per-call candidate ordering: the order in which the planner tries the facts of the initial
    /// state that match a condition. <see langword="null"/> (the default) falls back to the
    /// state's own default ordering (<see cref="PlanT.States.State.WithDefaultOrdering"/>), if it
    /// has one; an ordering given here takes the place of that default.
    /// </summary>
    /// <remarks>
    /// Facts the ordering ranks equal are tried in the canonical condition order, ascending
    /// ("The Canonical Condition Order" in docs/designs/planner.md). With no ordering here and no
    /// state default, the canonical order is the whole order. So the result is the same in every
    /// run however the state was built, and an ordering changes only which of several matching
    /// facts is tried first. The ordering is also passed through to
    /// <see cref="PlanT.States.State.Match(PlanT.Terms.Fact, PlanT.Unification.Substitution, System.Collections.Generic.IComparer{PlanT.Terms.GroundFact})"/>.
    /// </remarks>
    public IComparer<GroundFact>? CandidateOrdering { get; init; }

    /// <summary>
    /// The time source <see cref="Timeout"/> is measured against; defaults to
    /// <see cref="System.TimeProvider.System"/>. Tests substitute a fake so timeout behavior is
    /// exercised without waiting in real time.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// Whether condition selection expands every condition tied for the fewest candidates,
    /// instead of the single consumer-first winner. Defaults to <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// Per ADR-0008 decision 5, this is a heuristic-widening opt-in, not a completeness
    /// guarantee: it recovers cases the default consumer-first rule cannot see (the reuse
    /// opportunity is more than one regression deep — the docs/designs/planner.md
    /// two-regressions-deep example), at a cost the host chooses to pay. The design's measured
    /// figures: turning this on moves <c>survival-agent</c> from 164 to 6,653 nodes expanded and
    /// <c>blocks-world-sussman</c> from 17 to 730 — do not enable it on a hot path without
    /// measuring. It only helps tied-selection misses, not selection commitment.
    /// </remarks>
    public bool BranchOverTiedConditions { get; init; }

    /// <summary>
    /// Watches the search: called with one <see cref="SearchEvent"/> for each thing the search does,
    /// synchronously and in order, before <see cref="Planner.Plan"/> returns.
    /// <see langword="null"/> (the default) means nothing watches, and costs nothing.
    /// </summary>
    /// <remarks>
    /// Host contract (ADR-0014; "Search Observation" in docs/designs/planner.md):
    /// <list type="bullet">
    /// <item><description>Observing never changes the outcome, the node counts, or the order of the search. Events are immutable.</description></item>
    /// <item><description>To stop a search from inside the observer, cancel the token passed to <see cref="Planner.Plan"/>; the next bound check honours it.</description></item>
    /// <item><description>The observer's time counts toward <see cref="Timeout"/>.</description></item>
    /// <item><description>An exception it throws propagates out of <see cref="Planner.Plan"/> and never becomes a <see cref="PlanningFailure"/>.</description></item>
    /// <item><description>Concurrent calls that share an observer call it concurrently; synchronizing it is the host's job.</description></item>
    /// <item><description>A goal the initial state already satisfies is not searched for, so it produces no events.</description></item>
    /// <item><description>Later minor versions may add event kinds and rejection reasons. Ignore those you do not know.</description></item>
    /// </list>
    /// </remarks>
    public Action<SearchEvent>? Observer { get; init; }
}