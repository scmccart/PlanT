using PlanT.Terms;

namespace PlanT.Planning;

/// <summary>
/// The search a planning call runs, chosen by the host for each call (ADR-0016).
/// </summary>
/// <remarks>
/// The planner never replaces the strategy, runs two for one call, or picks one by looking at the
/// model. Every strategy returns only valid plans. They differ in what else they guarantee, as long
/// as no limit, timeout or cancellation stops the call:
/// <list type="table">
/// <listheader>
/// <term>Strategy</term>
/// <description>Returns the cheapest plan; finds a plan whenever one exists;
/// <see cref="PlanningFailureKind.SearchExhausted"/> proves there is no plan within
/// <see cref="PlannerOptions.MaxPlanLength"/>.</description>
/// </listheader>
/// <item><term><see cref="Forward"/></term><description>yes; yes; yes.</description></item>
/// <item><term><see cref="ForwardFast"/></term><description>no; yes; yes.</description></item>
/// <item><term><see cref="Backward"/></term><description>no; no; yes, with
/// <see cref="BackwardStrategy.MaxSelectionRevisits"/> unbounded.</description></item>
/// </list>
/// The forward strategies refuse a model that has an operator with a parameter that none of its
/// preconditions mentions (<see cref="PlanningFailureKind.StrategyCannotHandleModel"/>). The
/// backward strategy refuses a model that compares or computes numbers, and for now the forward
/// strategies refuse it too. The set of strategies is closed, and every implementation names them
/// the same.
/// </remarks>
public abstract record PlanningStrategy
{
    private protected PlanningStrategy()
    {
    }

    /// <summary>
    /// Forward progression with an estimate that is never too high. It returns the cheapest plan,
    /// finds a plan whenever one exists, and exhausts only when there is none. "Cheapest" is as
    /// exact as adding the costs as doubles is.
    /// </summary>
    public static ForwardStrategy Forward { get; } = new();

    /// <summary>
    /// Forward progression with an estimate that can be too high. It often expands fewer states
    /// than <see cref="Forward"/>. The plan need not be the cheapest. It finds a plan whenever one
    /// exists, and exhausts only when there is none.
    /// </summary>
    public static ForwardFastStrategy ForwardFast { get; } = new();

    /// <summary>
    /// Backward regression with every setting at its default. The plan need not be the cheapest.
    /// The search can miss a plan by ending in <see cref="PlanningFailureKind.UngroundPlanStep"/>.
    /// Exhaustion proves that there is no plan only while
    /// <see cref="BackwardStrategy.MaxSelectionRevisits"/> is unbounded. It needs no setup, which
    /// can make it faster in a large store when a few steps reach the goal.
    /// </summary>
    public static BackwardStrategy Backward { get; } = new();

    /// <summary>The strategy's shared name: <c>forward</c>, <c>forwardFast</c> or <c>backward</c>.</summary>
    public abstract string Name { get; }
}

/// <summary>The strategy <see cref="PlanningStrategy.Forward"/>.</summary>
public sealed record ForwardStrategy : PlanningStrategy
{
    /// <inheritdoc/>
    public override string Name => "forward";
}

/// <summary>The strategy <see cref="PlanningStrategy.ForwardFast"/>.</summary>
public sealed record ForwardFastStrategy : PlanningStrategy
{
    /// <inheritdoc/>
    public override string Name => "forwardFast";
}

/// <summary>
/// The strategy <see cref="PlanningStrategy.Backward"/>: it searches goal sets from the goal,
/// regressing them through operators. It carries the settings only this search reads, so a host
/// cannot set one for a call that would ignore it.
/// </summary>
public sealed record BackwardStrategy : PlanningStrategy
{
    /// <inheritdoc/>
    public override string Name => "backward";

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
    /// facts is tried first. The planner runs the ordering over the facts that match a condition,
    /// and only when more than one does.
    /// </remarks>
    public IComparer<GroundFact>? CandidateOrdering { get; init; }

    /// <summary>
    /// Whether the planner prefers every condition tied for the fewest candidates, instead of the
    /// single consumer-first winner. Defaults to <see langword="false"/>.
    /// </summary>
    /// <remarks>
    /// It changes the order of the search, not whether a plan can be reached: that is what
    /// <see cref="MaxSelectionRevisits"/> decides (ADR-0020). It can find a cheaper plan in the
    /// first pass, at a cost the host chooses to pay. The design's measured figures: turning this
    /// on moves <c>survival-agent</c> from 164 to 6,653 nodes expanded and
    /// <c>blocks-world-sussman</c> from 17 to 730 — do not enable it on a hot path without
    /// measuring.
    /// </remarks>
    public bool BranchOverTiedConditions { get; init; }

    /// <summary>
    /// How many moves on a path may be made for a condition other than the preferred one;
    /// <see langword="null"/> (the default) means no limit.
    /// </summary>
    /// <remarks>
    /// At each node the planner prefers one open condition. The achiever of the condition it works
    /// on becomes the last step of the remaining plan, so a search that never tries another
    /// condition misses every plan that ends differently. The planner therefore searches in passes
    /// that allow 0, 1, 2 and then any number of such revisits, and that share
    /// <see cref="PlannerOptions.MaxIterations"/> (docs/designs/planner.md, "Preferred Conditions
    /// and Alternatives").
    /// <para/>
    /// With no limit, <see cref="PlanningFailureKind.SearchExhausted"/> means that the goal has no
    /// plan within <see cref="PlannerOptions.MaxPlanLength"/>. The price is that a goal with no
    /// plan takes longer to report, and can trip a bound instead. Zero runs the first pass alone,
    /// under the whole iteration cap: a faster "no" that means only that this search found no plan.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int? MaxSelectionRevisits
    {
        get;
        init => field = value is < 0
            ? throw new ArgumentOutOfRangeException(nameof(value), value, "The limit must be non-negative.")
            : value;
    }
}