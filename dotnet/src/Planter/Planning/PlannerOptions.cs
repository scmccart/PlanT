namespace Planter.Planning;

/// <summary>
/// Per-invocation configuration for a planning call: the strategy, the performance bounds, the time
/// source they are measured against, and an optional search observer. Every member defaults so a
/// host can call the planner with no options at all — see the epic 04 design's Open Question 1:
/// safety-backstop <see cref="MaxIterations"/>, <see cref="MaxNodesCreated"/> and
/// <see cref="MaxGroundSteps"/>, with <see cref="Timeout"/> and <see cref="MaxPlanLength"/>
/// unbounded until a host opts in.
/// </summary>
public sealed record PlannerOptions
{
    /// <summary>
    /// The search the call runs; defaults to <see cref="PlanningStrategy.Forward"/>, which returns
    /// the cheapest plan. The limits, the clock and the observer apply whatever the strategy, except
    /// <see cref="MaxGroundSteps"/>, which the backward strategy does not read.
    /// </summary>
    /// <exception cref="ArgumentNullException">The value is null.</exception>
    public PlanningStrategy Strategy
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    } = PlanningStrategy.Forward;

    /// <summary>Safety backstop on nodes expanded before the search gives up; <see langword="null"/> means unbounded. Defaults to 20,000.</summary>
    public int? MaxIterations { get; init; } = 20_000;

    /// <summary>
    /// Cap on the nodes the search may create, which is the nodes it pushes onto the open list, the
    /// root included; <see langword="null"/> means no limit. Defaults to 200,000.
    /// </summary>
    /// <remarks>
    /// <see cref="MaxIterations"/> caps the nodes expanded, and one expanded node can push any number
    /// of children, so this is the bound on how much a call holds in memory. It bounds a count, not
    /// bytes: a node grows with the model. The limit is exact. The search never creates more nodes
    /// than this, and it fails with <see cref="PlanningFailureKind.NodeLimitReached"/> only when a
    /// node that passed every other check could not be pushed. A limit of zero fails any call whose
    /// goal does not already hold, before the root is pushed, unless the call fails earlier. To raise
    /// the limit, set a larger value; to remove it for a call, set <see langword="null"/>.
    /// </remarks>
    public int? MaxNodesCreated { get; init; } = 200_000;

    /// <summary>
    /// The most ground steps a forward strategy may hold in one call;
    /// <see langword="null"/> means no limit. Defaults to 500,000. The backward strategy does not
    /// read it.
    /// </summary>
    /// <remarks>
    /// A ground step is an operator with a value for each of its variables. A forward strategy lists
    /// every one that could ever apply before it searches, so a model with operators that pair many
    /// objects needs many. When some operator computes a number, steps are instead made during the
    /// search, as facts are reached. The limit is exact: as many steps as the limit are allowed, and
    /// one more fails with <see cref="PlanningFailureKind.GroundStepLimitReached"/>.
    /// <see cref="PlanningDiagnostics.GroundSteps"/> reports the count.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int? MaxGroundSteps
    {
        get;
        init => field = value is < 0
            ? throw new ArgumentOutOfRangeException(nameof(value), value, "The limit must be non-negative.")
            : value;
    } = 500_000;

    /// <summary>
    /// Wall-clock budget for the whole call, measured via <see cref="TimeProvider"/>;
    /// <see langword="null"/> (the default) means unbounded. It is checked before each node is
    /// expanded and, inside an expansion, before each candidate is examined. A forward strategy also
    /// checks it during its setup.
    /// </summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>Maximum steps a candidate plan may reach before its branch is pruned; <see langword="null"/> (the default) means unbounded.</summary>
    public int? MaxPlanLength { get; init; }

    /// <summary>
    /// The time source <see cref="Timeout"/> is measured against; defaults to
    /// <see cref="System.TimeProvider.System"/>. Tests substitute a fake so timeout behavior is
    /// exercised without waiting in real time.
    /// </summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// Watches the search: called with one <see cref="SearchEvent"/> for each thing the search does,
    /// synchronously and in order, before <see cref="Planner.Plan"/> returns.
    /// <see langword="null"/> (the default) means nothing watches, and costs nothing. The forward
    /// strategies deliver no event.
    /// </summary>
    /// <remarks>
    /// Host contract (ADR-0014; "Search Observation" in docs/designs/planner.md):
    /// <list type="bullet">
    /// <item><description>Observing never changes the outcome, the node counts, or the order of the search. Events are immutable.</description></item>
    /// <item><description>To stop a search from inside the observer, cancel the token passed to <see cref="Planner.Plan"/>; the next cancellation check honours it, which is before the next condition or candidate, not only before the next node.</description></item>
    /// <item><description>The observer's time counts toward <see cref="Timeout"/>.</description></item>
    /// <item><description>An exception it throws propagates out of <see cref="Planner.Plan"/> and never becomes a <see cref="PlanningFailure"/>.</description></item>
    /// <item><description>Concurrent calls that share an observer call it concurrently; synchronizing it is the host's job.</description></item>
    /// <item><description>A goal the initial state already satisfies, or whose conditions break a <see cref="Operators.Limit"/>, is not searched for, so it produces no events. Neither does a call whose start facts break one.</description></item>
    /// <item><description>Later minor versions may add event kinds and rejection reasons. Ignore those you do not know.</description></item>
    /// </list>
    /// </remarks>
    public Action<SearchEvent>? Observer { get; init; }
}