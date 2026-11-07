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
    /// Per-call candidate ordering passed through to
    /// <see cref="PlanT.States.State.Match(PlanT.Terms.Fact, PlanT.Unification.Substitution, System.Collections.Generic.IComparer{PlanT.Terms.GroundFact})"/>;
    /// <see langword="null"/> (the default) falls back to the state's own default ordering.
    /// </summary>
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
}