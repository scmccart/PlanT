using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Threading;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning.Forward;
using Planter.Plans;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

namespace Planter.Planning;

/// <summary>
/// The planner: <see cref="Plan"/> is the single entry point. It runs the search that
/// <see cref="PlannerOptions.Strategy"/> names: forward progression from the initial state, or
/// backward regression from the goal, exactly as docs/designs/planner.md's pseudocode describes.
/// Backward regression resolves against the initial state and regresses through standardized-apart
/// operator schemas, prepending each instantiated step so the final plan is in execution order.
/// A static pure function: every piece of search state (the open list, the node sequence
/// counter, the elapsed-time stopwatch) is local to one call, so concurrent calls need no
/// locking (design decision 1).
/// </summary>
/// <remarks>
/// Every strategy shares the goal-already-satisfied fast path. The rest of these remarks describe
/// <see cref="PlanningStrategy.Backward"/>, the resolve/regress moves. A regress discharges every open or protected condition the chosen step achieves (step reuse).
/// Condition selection is fewest-candidates-first with consumer-first and destroyers-first
/// tie-breaks, widened by <see cref="BackwardStrategy.BranchOverTiedConditions"/>. The condition it
/// picks is preferred, not committed to: the search runs in passes that may also regress the other
/// open conditions, up to <see cref="BackwardStrategy.MaxSelectionRevisits"/> (ADR-0020). The complete
/// clobber check prunes a branch only when a delete must equal a needed condition, and otherwise
/// records a nogood constraint. A partial discharge branch that no completion can save is abandoned,
/// and rejected once. Solutions are extracted under the two-phase cost scheme, and every
/// bound — <see cref="PlannerOptions.MaxIterations"/>, <see cref="PlannerOptions.MaxNodesCreated"/>,
/// <see cref="PlannerOptions.Timeout"/>, <see cref="PlannerOptions.MaxPlanLength"/> (as branch
/// pruning), and cooperative cancellation — exits as a distinct <see cref="PlanningFailureKind"/>
/// carrying full diagnostics. The iteration cap and the node limit are checked at different
/// points: the iteration cap before each node is expanded (it bounds pops), the node limit before
/// each push (it bounds pushes). Cancellation and the timeout are checked before each node is
/// expanded and again inside an expansion, before each condition is selected and before each
/// candidate is examined, so a stop never waits for a whole expansion to finish. The search can
/// still miss a plan; see the "Completeness Boundary" in docs/designs/planner.md.
/// </remarks>
public static class Planner
{
    /// <summary>
    /// Searches for a plan achieving <paramref name="goal"/> from <paramref name="initialState"/>
    /// using <paramref name="schemas"/>. Returns a <see cref="Result{TValue,TError}"/> whose
    /// success side carries the ground <see cref="Plans.Plan"/> plus <see cref="PlanningDiagnostics"/>,
    /// and whose failure side carries the <see cref="PlanningFailureKind"/> plus the same
    /// diagnostics shape. "No plan found" is always a returned value, never an exception — see
    /// the type remarks for what this task's slice of the search implements.
    /// </summary>
    /// <param name="initialState">The state the plan must start from.</param>
    /// <param name="schemas">The validated operator schemas the search may draw plan steps from.</param>
    /// <param name="goal">The conjunction of conditions the returned plan must achieve.</param>
    /// <param name="options">
    /// The strategy and the per-call bounds; <see langword="null"/> uses
    /// <see cref="PlannerOptions"/>'s defaults.
    /// </param>
    /// <param name="cancellationToken">
    /// Polled before each node is expanded, and inside an expansion before each condition is
    /// selected and before each candidate is examined, ahead of the timeout at each. Per ADR-0002, a
    /// cancelled token is an expected, bounded-search outcome, not a defect: it exits through
    /// <see cref="PlanningFailureKind.Cancelled"/> with full diagnostics, deliberately never
    /// throwing <see cref="OperationCanceledException"/> — a deviation from the usual .NET
    /// convention, made so every "stopped early" case shares one failure-value exit.
    /// </param>
    public static Result<PlanningSuccess, PlanningFailure> Plan(
        State initialState,
        SchemaSet schemas,
        Goal goal,
        PlannerOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(schemas);
        ArgumentNullException.ThrowIfNull(goal);

        options ??= new PlannerOptions();
        var startTimestamp = options.TimeProvider.GetTimestamp();

        // Before the goal, so that a false limit is not passed over because the goal happens to hold.
        if (LimitChecks.StartBreach(schemas.Limits, initialState) is { } startBreach)
        {
            return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.LimitBroken(
                BeforeSearch(initialState, goal, options, startTimestamp), startBreach));
        }

        // Design decision 9: goal-already-satisfied fast path — an empty plan, trivially.
        if (goal.IsSatisfiedBy(initialState, out _))
        {
            var fastPathDiagnostics = new PlanningDiagnostics(
                nodesExpanded: 0,
                nodesCreated: 0,
                elapsed: options.TimeProvider.GetElapsedTime(startTimestamp),
                closestGoalSet: [],
                closestPartialPlanLength: 0,
                planLengthBoundPruned: false);

            return Result.Success<PlanningSuccess, PlanningFailure>(
                new PlanningSuccess(new Plans.Plan([], goal, new Cost(0)), fastPathDiagnostics));
        }

        // Before the strategy looks at the model, because the answer is the same under every one.
        if (LimitChecks.ConditionsBreach(schemas.Limits, goal.Conditions, Substitution.Empty) is { } goalBreach)
        {
            return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.GoalBreaksLimit(
                BeforeSearch(initialState, goal, options, startTimestamp), goalBreach.Limit));
        }

        var outcome = options.Strategy switch
        {
            ForwardStrategy => ForwardSearch.Plan(
                initialState, schemas, goal, options, Estimate.Max, startTimestamp, cancellationToken),
            ForwardFastStrategy => ForwardSearch.Plan(
                initialState, schemas, goal, options, Estimate.Sum, startTimestamp, cancellationToken),
            BackwardStrategy backward => PlanBackward(
                initialState, schemas, goal, options, backward, startTimestamp, cancellationToken),
            _ => throw new NotSupportedException($"Unknown PlanningStrategy case '{options.Strategy.GetType()}'."),
        };

        // A plan that breaks a limit shows the limit to be false, so the model contradicts itself. The
        // host is told, and nothing is returned.
        if (outcome.IsSuccess
            && LimitChecks.PlanBreach(schemas.Limits, initialState, outcome.Value.Plan.Steps) is { } planBreach)
        {
            return Result.Failure<PlanningSuccess, PlanningFailure>(
                PlanningFailure.LimitBroken(outcome.Value.Diagnostics, planBreach));
        }

        return outcome;
    }

    // What a failure of a call that ran no search reports: the start state is the closest one, and
    // what it lacks is each goal condition that no fact of it matches.
    internal static PlanningDiagnostics BeforeSearch(
        State initialState, Goal goal, PlannerOptions options, long startTimestamp, int groundSteps = 0) => new(
        nodesExpanded: 0,
        nodesCreated: 0,
        elapsed: options.TimeProvider.GetElapsedTime(startTimestamp),
        closestGoalSet: goal.UnmetConditions(initialState)
            .OrderBy(static fact => fact, Comparer<Fact>.Create(ConditionOrder.CompareConditions)),
        closestPartialPlanLength: 0,
        planLengthBoundPruned: false,
        groundSteps: groundSteps);

    // The first operator in registration order that compares or computes numbers, or else the goal
    // when it compares them.
    internal static StrategyRefusal? RefuseNumbers(SchemaSet schemas, Goal goal, PlanningStrategy strategy)
    {
        var name = schemas.Schemas
            .FirstOrDefault(static schema => schema.Computes || !schema.Comparisons.IsEmpty)?.Name;

        return name is null && goal.Comparisons.IsEmpty
            ? null
            : new StrategyRefusal(strategy, name, new UsesNumbers());
    }

    // The search of the backward strategy, from the goal, for a goal that does not already hold.
    private static Result<PlanningSuccess, PlanningFailure> PlanBackward(
        State initialState,
        SchemaSet schemas,
        Goal goal,
        PlannerOptions options,
        BackwardStrategy strategy,
        long startTimestamp,
        CancellationToken cancellationToken)
    {
        if (RefuseNumbers(schemas, goal, options.Strategy) is { } refusal)
        {
            return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.StrategyCannotHandleModel(
                BeforeSearch(initialState, goal, options, startTimestamp), refusal));
        }

        // Diagnostics track the best node seen so far — lowest heuristic estimate, ties broken
        // by lowest f — across every node ever pushed, root included, so a bound trip still
        // reports how close the search got. Before the root is pushed the best node is the goal
        // itself, so a limit that stops the call before the root reports the goal's own
        // conditions.
        var bestOpen = ImmutableList.CreateRange(goal.Conditions);
        var bestPlanLength = 0;
        var bestH = double.PositiveInfinity;
        var bestF = double.PositiveInfinity;

        // Set by the MaxPlanLength regress-time prune below; flows into every diagnostics
        // snapshot from that point on (design decision 3), so a SearchExhausted alongside this
        // flag means "no plan within the cap", not "provably no plan at all".
        var planLengthBoundPruned = false;

        // The nodes created so far (the next sequence number) and the checks the moves run.
        var bounds = new SearchBounds(options, startTimestamp, cancellationToken);

        // Design "Diagnostics do not leak goal order": sorted into the canonical order at the one
        // reporting boundary, so two goal orders' ClosestGoalSet compare element-for-element
        // identical even though bestOpen is tracked unsorted in Consider below.
        PlanningDiagnostics BuildDiagnostics(int expanded, IEnumerable<Fact> closestGoalSet, int closestPartialPlanLength) =>
            new(
                expanded,
                (int)Math.Min(bounds.NodesCreated, int.MaxValue),
                options.TimeProvider.GetElapsedTime(startTimestamp),
                closestGoalSet.OrderBy(static fact => fact, Comparer<Fact>.Create(ConditionOrder.CompareConditions)),
                closestPartialPlanLength,
                planLengthBoundPruned);

        // One O(n) pass each, computed once for the whole search: fewest-candidates-first
        // condition selection is an upper-bound estimate, not an exact unification count.
        // SelectionTables additionally carries the needs/supplies relation the consumer-first
        // tie-break reads and the destroys relation the destroyers-first tie-break reads — also
        // one pass, never rebuilt per node (design "The default selection rule").
        var tables = BuildSelectionTables(initialState, schemas);

        var queue = new PriorityQueue<SearchNode, (double F, long Sequence)>();

        // Until a child is given its own Sequence in Push, the candidate still carries its
        // parent's, which is the parent's node id.
        void Consider(SearchNode candidate) => Push(candidate, candidate.Sequence, move: null);

        // `parent` is null on a root; `move` is null on a root and when nothing observes the search.
        void Push(SearchNode candidate, long? parent, SearchMove? move)
        {
            var child = candidate with { Sequence = bounds.NodesCreated++ };
            var h = strategy.Heuristic(child.Open, child.Theta, initialState);
            var f = child.G + h;
            queue.Enqueue(child, (f, child.Sequence));

            if (h < bestH || (h == bestH && f < bestF))
            {
                bestH = h;
                bestF = f;
                bestOpen = child.Open;
                bestPlanLength = child.Plan.Count;
            }

            if (options.Observer is not null)
            {
                ReportCreated(options.Observer, child, parent, move, h);
            }
        }

        // Stays null without an observer, so the moves build no SearchMove and Consider is used.
        Action<SearchNode, SearchMove>? considerObserved = options.Observer is null
            ? null
            : (candidate, move) => Push(candidate, candidate.Sequence, move);

        var nodesExpanded = 0;

        // The first solution node whose extraction failed to ground, if any, and that node's step
        // count. Surfaces only when the queue empties; a tripped bound (cancellation, iteration
        // limit, timeout) carries no payload even if this is set, because the search stopped
        // before proving no groundable solution exists.
        UngroundedStep? firstUngrounded = null;
        var firstUngroundedPlanLength = 0;

        // The passes (design "Preferred Conditions and Alternatives"). Each is a search from a new
        // root with an empty open list. The counts, the sequence numbers, the best node and the
        // first unground solution carry on from the pass before.
        var passes = Passes(options, strategy);
        for (var passIndex = 0; passIndex < passes.Count; passIndex++)
        {
            var pass = passes[passIndex];
            queue.Clear();
            var withheld = false; // whether the revisit limit has kept this pass from an alternative
            var startedAt = nodesExpanded;

            // The push checkpoint covers the root too: a limit of zero fails here, before any event
            // and before the first bound check, so it is reported even when the call is already
            // cancelled.
            if (bounds.CheckPush() is PlanningFailureKind rootStop)
            {
                return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.Of(
                    rootStop,
                    BuildDiagnostics(nodesExpanded, bestOpen, bestPlanLength)));
            }

            if (passIndex > 0 && options.Observer is not null)
            {
                var left = options.MaxIterations - startedAt;
                options.Observer(new PassStarted(
                    pass.RevisitLimit,
                    pass.Share is int share && left is int remaining ? Math.Min(share, remaining) : pass.Share ?? left));
            }

            Push(
                new SearchNode(
                    Open: ImmutableList.CreateRange(goal.Conditions),
                    Protected: ImmutableList<Fact>.Empty,
                    Theta: Substitution.Empty,
                    Plan: ImmutableList<OperatorSchema>.Empty,
                    Nogoods: ImmutableList<Nogood>.Empty,
                    G: 0,
                    Sequence: 0), // Push assigns it
                parent: null,
                move: null);

            while (true)
            {
                // Checkpoint order (design decision 3 / ADR-0002), pinned: cancellation, the
                // iteration cap, the timeout, an empty open list, then the pass's share. Cancellation
                // outranks the passive bounds — a host's explicit stop signal always wins, even over
                // an already-tripped iteration cap.
                if (cancellationToken.IsCancellationRequested)
                {
                    return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.Of(
                        PlanningFailureKind.Cancelled,
                        BuildDiagnostics(nodesExpanded, bestOpen, bestPlanLength)));
                }

                if (options.MaxIterations is int maxIterations && nodesExpanded >= maxIterations)
                {
                    return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.Of(
                        PlanningFailureKind.IterationLimitReached,
                        BuildDiagnostics(nodesExpanded, bestOpen, bestPlanLength)));
                }

                if (options.Timeout is TimeSpan timeout && options.TimeProvider.GetElapsedTime(startTimestamp) >= timeout)
                {
                    return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.Of(
                        PlanningFailureKind.TimeoutReached,
                        BuildDiagnostics(nodesExpanded, bestOpen, bestPlanLength)));
                }

                // The pass ends: its open list is empty, or it has used its share. The last pass has
                // no share to run out of.
                if (queue.Count == 0 || nodesExpanded - startedAt >= pass.Share)
                {
                    break;
                }

                var node = queue.Dequeue();
                nodesExpanded++;
                if (options.Observer is not null)
                {
                    options.Observer(new NodeExpanded(node.Sequence));
                }

                if (node.Open.IsEmpty)
                {
                    var extraction = ExtractSolution(node, goal, initialState);
                    if (extraction.IsSuccess)
                    {
                        if (options.Observer is not null)
                        {
                            options.Observer(new SolutionAccepted(node.Sequence));
                        }

                        // A solution node's own diagnostics: the open (goal) set is empty by
                        // definition, and the closest partial plan length is the solution's own step
                        // count.
                        return Result.Success<PlanningSuccess, PlanningFailure>(new PlanningSuccess(
                            extraction.Value,
                            BuildDiagnostics(nodesExpanded, closestGoalSet: [], node.Plan.Count)));
                    }

                    // ADR-0005 (amended Decision 2): an unground solution node is skipped exactly like
                    // a pruned branch, so a costlier but groundable solution still behind it in the
                    // queue can be returned. Only the first payload is kept — the lowest (f, sequence)
                    // unground solution, so the reported diagnostic is deterministic. A solution node
                    // has no open conditions, so there is nothing further to expand from it.
                    if (firstUngrounded is null)
                    {
                        firstUngrounded = extraction.Error;
                        firstUngroundedPlanLength = node.Plan.Count;
                    }

                    if (options.Observer is not null)
                    {
                        options.Observer(new SolutionSkipped(node.Sequence, extraction.Error));
                    }

                    continue;
                }

                // The preferred condition(s): one by default (the consumer-first / destroyers-first
                // rule), every tied-best one when BackwardStrategy.BranchOverTiedConditions is set. Each
                // branches on both the RESOLVE move (against the initial state) and the REGRESS move
                // (through every schema). Then, unless the pass's revisit limit forbids it, every
                // other open condition is regressed as an alternative, in canonical order (ADR-0020).
                // An alternative has no RESOLVE move: resolving fixes no step order, so resolving the
                // preferred condition first loses nothing.
                //
                // A bound that trips inside the expansion ends the call there. The node being expanded
                // is already counted, the nodes created so far stay counted, and the open list is not
                // searched for a solution node; no event is delivered after the bound trips. The
                // checkpoint before each selected condition runs ahead of its ConditionSelected event.
                var conditions = SelectConditions(node.Open, tables, strategy.BranchOverTiedConditions);
                var preferredCount = conditions.Count;
                if (preferredCount < node.Open.Count)
                {
                    if (node.Revisits >= pass.RevisitLimit)
                    {
                        withheld = true;
                    }
                    else
                    {
                        var alternatives = CanonicalIndices(node.Open, offset: 0).Except(conditions).ToList();
                        conditions.AddRange(alternatives);
                    }
                }

                for (var position = 0; position < conditions.Count; position++)
                {
                    if (bounds.CheckCandidate() is PlanningFailureKind conditionStop)
                    {
                        return StoppedInsideExpansion(conditionStop);
                    }

                    var conditionIndex = conditions[position];
                    var alternative = position >= preferredCount;
                    var condition = node.Open[conditionIndex];

                    if (options.Observer is not null)
                    {
                        options.Observer(new ConditionSelected(node.Sequence, node.Theta.Apply(condition), alternative));
                    }

                    // No operator adds it, so it has no regress move. Stopping before the copies
                    // below keeps a node with thousands of such conditions linear.
                    if (alternative && !tables.AddEffectBuckets.ContainsKey(ConditionKey(condition)))
                    {
                        continue;
                    }

                    var openWithoutCondition = node.Open.RemoveAt(conditionIndex);

                    // The skip rule: regressing a condition worked on earlier already gives the
                    // branches that would discharge it here. The positions are in
                    // openWithoutCondition.
                    var keepOnly = alternative
                        ? conditions.Take(position).Select(earlier => earlier > conditionIndex ? earlier - 1 : earlier).ToList()
                        : null;

                    // Move 1: RESOLVE against the initial state.
                    if (!alternative
                        && ResolveMove(
                            node, condition, openWithoutCondition, initialState, schemas.Limits, options, Consider, considerObserved, bounds)
                            is PlanningFailureKind resolveStop)
                    {
                        return StoppedInsideExpansion(resolveStop);
                    }

                    // Move 2: REGRESS through an operator whose add list achieves the condition.
                    if (RegressMove(
                        node,
                        condition,
                        openWithoutCondition,
                        initialState,
                        schemas,
                        options,
                        reportPlanLengthBoundPruned: () => planLengthBoundPruned = true,
                        Consider,
                        considerObserved,
                        bounds,
                        keepOnly,
                        alternative) is PlanningFailureKind regressStop)
                    {
                        return StoppedInsideExpansion(regressStop);
                    }
                }
            }

            // A pass that emptied its open list and withheld nothing is the last: a wider pass would
            // only repeat it.
            if (queue.Count == 0 && !withheld)
            {
                break;
            }
        }

        // Exhaustion.
        if (firstUngrounded is null)
        {
            return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.Of(
                PlanningFailureKind.SearchExhausted,
                BuildDiagnostics(nodesExpanded, bestOpen, bestPlanLength)));
        }

        // Exhaustion with a skipped unground solution is not proof of absence — a plan shape
        // reached the goal but could not be instantiated — so it reports UngroundPlanStep with that
        // first payload instead of SearchExhausted. Nodes expanded and elapsed are the exhaustion
        // snapshot; the closest goal set and partial plan length describe the first skipped
        // solution node (empty open set, its own step count) rather than best-node tracking, which
        // can tie a solution node with the regressed node that produced it and keep the latter.
        return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.UngroundPlanStep(
            BuildDiagnostics(nodesExpanded, closestGoalSet: [], firstUngroundedPlanLength),
            firstUngrounded));

        // The diagnostics are the search as it stands: the node being expanded is counted in
        // nodesExpanded, every push so far in nodesCreated and in the closest goal set. The kind
        // is the bound that tripped, and it carries no ungrounded step even if one was skipped.
        Result<PlanningSuccess, PlanningFailure> StoppedInsideExpansion(PlanningFailureKind kind) =>
            Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.Of(
                kind,
                BuildDiagnostics(nodesExpanded, bestOpen, bestPlanLength)));
    }

    // One pass of the search. Share is the iterations the pass may use; null, on the last pass
    // only, means all that are left.
    private readonly record struct Pass(int? RevisitLimit, int? Share);

    // The first pass's least share, unless the whole cap is smaller. It makes certain that a call
    // with a cap of this or less gives the first pass every iteration it would have had alone.
    private const int FirstPassMinimum = 1_000;

    // The iteration cap that a call without one divides between its early passes. Without it, a
    // first pass that never ends would keep the others from starting.
    private const int SharedCapWhenUnbounded = 20_000;

    // The passes of a call, in order.
    private static List<Pass> Passes(PlannerOptions options, BackwardStrategy strategy)
    {
        var cap = options.MaxIterations ?? SharedCapWhenUnbounded;
        var quarter = cap / 4;
        var last = strategy.MaxSelectionRevisits;
        (int Limit, int Share)[] early =
            [(0, Math.Max(quarter, Math.Min(FirstPassMinimum, cap))), (1, quarter), (2, quarter)];

        List<Pass> passes =
        [
            .. early
                .Where(pass => (last is null || pass.Limit < last) && (pass.Limit == 0 || pass.Share > 0))
                .Select(static pass => new Pass(pass.Limit, pass.Share)),
            new Pass(last, Share: null),
        ];
        return passes;
    }

    // The checks the moves run inside an expansion, and the count they read. One per Plan call.
    // Tests that call a move directly pass none, and then nothing is checked.
    internal sealed class SearchBounds(PlannerOptions options, long startTimestamp, CancellationToken cancellationToken)
    {
        /// <summary>The nodes pushed so far, which is the next sequence number.</summary>
        public long NodesCreated { get; set; }

        // The checkpoint inside an expansion (design "Performance Controls"): cancellation, then
        // the timeout, with the clock read only when a timeout is set. It runs before each condition
        // is selected and before each candidate is examined, so a tripped bound ends the call
        // within the work of one candidate and no event follows it. The iteration cap is not
        // rechecked here, because the count of pops cannot change inside an expansion.
        public PlanningFailureKind? CheckCandidate()
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return PlanningFailureKind.Cancelled;
            }

            if (options.Timeout is TimeSpan timeout && options.TimeProvider.GetElapsedTime(startTimestamp) >= timeout)
            {
                return PlanningFailureKind.TimeoutReached;
            }

            return null;
        }

        // The push checkpoint (design "Performance Controls"): run before every push, the root's
        // included, and only once the node has passed every other check. NodesCreated is the
        // number of nodes created so far, so the count never exceeds the limit and a rejected
        // candidate never trips it.
        public PlanningFailureKind? CheckPush() =>
            options.MaxNodesCreated is int limit && NodesCreated >= limit
                ? PlanningFailureKind.NodeLimitReached
                : null;
    }

    // --- Search observation (ADR-0014; docs/designs/planner.md's "Search Observation") ---
    //
    // Every caller tests for an observer first, so nothing here — and no substitution applied for
    // an event — runs in an unobserved search. These are separate methods, not lambdas at the event
    // points, because a lambda there would make the search allocate a closure with or without an
    // observer.

    private static void ReportCreated(
        Action<SearchEvent> observer, SearchNode node, long? parent, SearchMove? move, double h) =>
        observer(new NodeCreated(
            node.Sequence, parent, move, node.Open.Select(node.Theta.Apply), node.G, h, node.Plan.Count));

    private static void ReportRejected(
        Action<SearchEvent> observer,
        SearchNode node,
        Fact condition,
        SearchCandidate candidate,
        RejectionReason reason) =>
        observer(new CandidateRejected(node.Sequence, node.Theta.Apply(condition), candidate, reason));

    private static Regressed DescribeRegress(
        SearchNode node,
        Fact condition,
        ImmutableList<Fact> openWithoutCondition,
        OperatorSchema standardized,
        DischargeBranch branch) =>
        new(
            node.Theta.Apply(condition),
            standardized.Name,
            standardized.Parameters.Select(branch.Theta.Apply),
            // Discharged holds positions in the order the discharge walk visited them.
            branch.Discharged.Select(index => branch.Theta.Apply(
                index < openWithoutCondition.Count
                    ? openWithoutCondition[index]
                    : node.Protected[index - openWithoutCondition.Count])));

    // Move 1: RESOLVE against the initial state — the condition moves open → protected. A resolve
    // introduces no new nogoods of its own (rule 1 only fires on a regress move's delete list); it
    // only ever narrows θ, so rule 2 checks the parent's nogoods alone under the resolve's θ′
    // (design "Expanding a node" step 2). A violated child is not pushed and — critically —
    // consumes no sequence number, so the check must run before <paramref name="consider"/> (which
    // assigns one in production). A free-standing method (rather than staying inlined in
    // <see cref="Plan"/>) so the no-sequence-number-on-violation invariant can be probed directly
    // in tests, mirroring the Rust port's `resolve_move` and this file's own `RegressMove`.
    // <paramref name="considerObserved"/>, when given, receives each child in place of
    // <paramref name="consider"/>, together with the move that produced it.
    //
    // The matches are tried in a specified order (design "Push order" step 2 and "Candidate
    // ordering"), because each pushed child takes the next sequence number and sequence numbers
    // break f-ties: the order decides the plan, the node count, and a failure's closest goal set.
    // The host's candidate ordering decides first. It is the one supplied for the call, or else the
    // state's default. The canonical condition order, ascending, then orders the facts the host
    // ranks equal, and is the whole order when the host has no ordering. State.Match promises no
    // order for facts its ordering ranks equal (they come out in hash order, seeded per process),
    // so the sort here is what makes the result a function of the fact set and not of how the
    // state was built.
    //
    // Returns the bound that tripped inside the move, or null: cancellation or the timeout at the
    // checkpoint before each candidate, or the created-node limit at a push. With no
    // <paramref name="bounds"/> (a test calling the move directly) nothing is checked.
    internal static PlanningFailureKind? ResolveMove(
        SearchNode node,
        Fact condition,
        ImmutableList<Fact> openWithoutCondition,
        State initialState,
        IReadOnlyList<Limit> limits,
        PlannerOptions options,
        Action<SearchNode> consider,
        Action<SearchNode, SearchMove>? considerObserved = null,
        SearchBounds? bounds = null)
    {
        // The matches are read unordered and sorted once, here. Asking the store to order them by
        // the host's ordering first would run the host's comparer over the whole bucket and then
        // again in this sort.
        var matches = initialState.MatchUnordered(condition, node.Theta).ToList();

        // Most resolves have at most one match, which needs no order. Two matches never share a
        // fact and the canonical order ranks no two distinct ground facts equal, so the combined
        // order is total and the sort need not be stable (List<T>.Sort is not). Several matches
        // come from one bucket, so they share a functor and arity and only their arguments need
        // comparing.
        if (matches.Count > 1)
        {
            // Captured from a local of this block, so the closure is allocated only when a sort
            // runs with a host ordering, not on every resolve.
            var ordering = (options.Strategy as BackwardStrategy)?.CandidateOrdering ?? initialState.DefaultOrdering;
            matches.Sort(ordering is null
                ? static (a, b) => ConditionOrder.CompareArguments(a.Fact, b.Fact)
                : (a, b) =>
                {
                    var host = ordering.Compare(a.Fact, b.Fact);
                    return host != 0 ? host : ConditionOrder.CompareArguments(a.Fact, b.Fact);
                });
        }

        foreach (var match in matches)
        {
            if (bounds?.CheckCandidate() is PlanningFailureKind candidateStop)
            {
                return candidateStop;
            }

            var thetaPrime = match.Bindings;
            var pending = CheckNogoods(node.Nogoods, thetaPrime, out var violated);
            if (pending is null)
            {
                if (options.Observer is not null)
                {
                    ReportRejected(
                        options.Observer,
                        node,
                        condition,
                        new FactCandidate(match.Fact),
                        new ViolatesConstraint(thetaPrime.Apply(violated!.Needed)));
                }

                continue;
            }

            // The limit check, over what the child needs just before its plan runs: the open
            // conditions and those matched to a start fact, this one included.
            if (limits.Count > 0
                && LimitChecks.ConditionsBreach(
                    limits, openWithoutCondition.Concat(node.Protected).Append(condition), thetaPrime) is { } breach)
            {
                if (options.Observer is not null)
                {
                    ReportRejected(
                        options.Observer,
                        node,
                        condition,
                        new FactCandidate(match.Fact),
                        new BreaksLimit(breach.Limit, breach.Conditions));
                }

                continue;
            }

            // The push checkpoint: the candidate has passed every other check.
            if (bounds?.CheckPush() is PlanningFailureKind pushStop)
            {
                return pushStop;
            }

            var child = node with
            {
                Open = openWithoutCondition,
                Protected = node.Protected.Add(condition),
                Theta = thetaPrime,
                Nogoods = pending,
            };

            if (considerObserved is null)
            {
                consider(child);
            }
            else
            {
                considerObserved(child, new Resolved(node.Theta.Apply(condition), match.Fact));
            }
        }

        return null;
    }

    // Move 2: REGRESS through an operator whose add list achieves the condition. Per ADR-0008
    // decision 1, a regress discharges every open condition the chosen instance's add list
    // achieves, not only the selected one — and, per design D2, every protected condition it
    // re-adds. EnumerateDischarges walks the remaining open conditions and then the protected
    // ones, each in canonical order, and yields one branch per reachable
    // (substitution, discharged-set) pair. The clobber check (design decision 4 / ADR-0008
    // decision 2) is therefore run per branch, against
    // (open − selected − discharged) ∪ (protected − discharged) under that branch's post-discharge
    // substitution — it varies by schema, add effect, AND discharge branch now, so it can
    // no longer be hoisted out of the inner loops the way the pre-Epic-14 version hoisted it.
    // A free-standing method (rather than staying inlined in <see cref="Plan"/>) so discharge
    // mechanics can be probed directly in tests, mirroring the Rust port's `regress_move`.
    // <paramref name="consider"/> is the caller's queue-and-diagnostics hook (production) or a
    // plain child collector (tests); <paramref name="reportPlanLengthBoundPruned"/> is invoked
    // once per pruned branch, matching the production flag it flows into.
    // <paramref name="considerObserved"/> replaces <paramref name="consider"/> when given, as in
    // <see cref="ResolveMove"/>.
    //
    // EnumerateDischarges yields one branch at a time, and each is a candidate: it is checked
    // against the bounds before it is examined, and a branch the walk has not reached is never
    // built. A partial branch that no completion can save is abandoned by the walk and is one
    // candidate, rejected once. Returns the bound that tripped, or null, as <see cref="ResolveMove"/> does.
    //
    // <paramref name="keepOnly"/> is the skip rule: positions in openWithoutCondition that no
    // branch may discharge. <paramref name="alternative"/> says the condition is an alternative to
    // the preferred one, so each child counts one more revisit.
    internal static PlanningFailureKind? RegressMove(
        SearchNode node,
        Fact condition,
        ImmutableList<Fact> openWithoutCondition,
        State initialState,
        SchemaSet schemas,
        PlannerOptions options,
        Action reportPlanLengthBoundPruned,
        Action<SearchNode> consider,
        Action<SearchNode, SearchMove>? considerObserved = null,
        SearchBounds? bounds = null,
        IReadOnlyList<int>? keepOnly = null,
        bool alternative = false)
    {
        // The canonical-order walk EnumerateDischarges needs is a function of
        // `openWithoutCondition` alone (design "Expanding a node" step 4.1) — invariant across
        // every (schema, add effect) pair below, so it is computed once per selected condition
        // here rather than re-sorted inside the innermost loop.
        // The walk covers `open − selected` in canonical order, then `protected` in canonical
        // order (design D2/D3). Indices address the two lists taken as one sequence: an index at or
        // past openLength names the protected condition at `index − openLength`.
        var openLength = openWithoutCondition.Count;
        var protectedConditions = node.Protected;
        var canonicalOrder = CanonicalIndices(openWithoutCondition, offset: 0);
        canonicalOrder.AddRange(CanonicalIndices(protectedConditions, offset: openLength));

        foreach (var schema in schemas.Schemas)
        {
            var standardized = schema.StandardizeApart();
            foreach (var effect in standardized.PlainAdds)
            {
                var thetaPrime = Unifier.Unify(condition, effect, node.Theta);
                if (thetaPrime is null)
                {
                    continue;
                }

                foreach (var walkedBranch in EnumerateDischarges(
                    canonicalOrder, standardized, thetaPrime, openWithoutCondition, protectedConditions, node.Nogoods, keepOnly))
                {
                    if (bounds?.CheckCandidate() is PlanningFailureKind candidateStop)
                    {
                        return candidateStop;
                    }

                    if (walkedBranch is AbandonedBranch abandoned)
                    {
                        if (options.Observer is not null)
                        {
                            var fact = abandoned.Theta.Apply(abandoned.Needed);
                            ReportRejected(
                                options.Observer,
                                node,
                                condition,
                                new OperatorCandidate(schema.Name),
                                abandoned is DeletesNeededBranch
                                    ? new DeletesNeeded(fact)
                                    : new ViolatesConstraint(fact));
                        }

                        continue;
                    }

                    var branch = (DischargeBranch)walkedBranch;

                    // The open conditions this instance did NOT discharge — open − selected −
                    // discharged — by original position, so a duplicate fact in `open` is
                    // never over-removed just because one occurrence was discharged.
                    // `branch.Discharged` is at most a handful of indices (one per remaining open
                    // or protected condition this instance's add list achieves), so a linear
                    // Contains scan over the small, duplicate-free ImmutableList is cheaper than
                    // hashing into a fresh HashSet for a set this small (mirrors the Rust port's
                    // `enumerate_discharges`).
                    var kept = ImmutableList.CreateRange(
                        openWithoutCondition.Where((_, index) => !branch.Discharged.Contains(index)));

                    // The protected conditions this instance did not re-add (design D2). A
                    // discharged protected condition leaves `Protected`: the instance supplies it,
                    // so it is not moved to `Open` and is not probed. In the common case nothing
                    // protected was discharged, and the child shares the parent's list unchanged.
                    var keptProtected = branch.Discharged.Any(index => index >= openLength)
                        ? ImmutableList.CreateRange(
                            protectedConditions.Where((_, index) => !branch.Discharged.Contains(openLength + index)))
                        : protectedConditions;

                    // Clobber check, step 3.1 (rule 1, recording): probe unifications are
                    // discarded, never merged into θ. The conditions the plan still depends on are
                    // kept ∪ keptProtected, probed in that order (design "Expanding a node" step 3.1)
                    // — load-bearing for nodesExpanded. Anything merely unifiable is collected as a
                    // new Nogood, so the branch survives under a constraint (ADR-0009). The walk
                    // abandons a branch with an identical pair before it is complete, so none is
                    // left to prune here.
                    var (clobbered, newNogoods) = ProbeClobbers(standardized.DeleteList, kept, keptProtected, branch.Theta);

                    // Step 3.2 (rule 2): the parent's nogoods, then this move's newly recorded
                    // ones, in that order, under the branch's post-discharge θ″, dropping the
                    // settled and the duplicates. The walk has abandoned every branch that violates
                    // one of the parent's, and a nogood recorded under θ″ is not identical under
                    // it, so none is violated. `AddRange` is skipped entirely when this regress
                    // recorded nothing new (the common case on a problem with few or no delete
                    // effects): `node.Nogoods` already IS the correct combined list in that case,
                    // so concatenating would only clone it for no reason.
                    var combinedNogoods = newNogoods.IsEmpty ? node.Nogoods : node.Nogoods.AddRange(newNogoods);
                    var pending = CheckNogoods(combinedNogoods, branch.Theta);
                    if (clobbered is not null || pending is null)
                    {
                        Debug.Assert(false, $"planner bug: a complete discharge branch of '{schema.Name}' was ruled out late");
                        continue;
                    }

                    // The limit check. The child's conditions must all hold just before its plan
                    // runs, the protected ones too, so if a true limit rules them out no valid plan
                    // passes through the child.
                    if (schemas.Limits.Count > 0
                        && LimitChecks.ConditionsBreach(
                            schemas.Limits,
                            kept.Concat(standardized.Preconditions).Concat(keptProtected),
                            branch.Theta) is { } breach)
                    {
                        if (options.Observer is not null)
                        {
                            ReportRejected(
                                options.Observer,
                                node,
                                condition,
                                new OperatorCandidate(schema.Name),
                                new BreaksLimit(breach.Limit, breach.Conditions));
                        }

                        continue;
                    }

                    // MaxPlanLength prunes the branch rather than aborting the call (design
                    // decision 3): a plan of exactly the cap length is legal, so the check is
                    // on the length the child WOULD have, one step longer than its parent.
                    if (options.MaxPlanLength is int maxPlanLength && node.Plan.Count + 1 > maxPlanLength)
                    {
                        reportPlanLengthBoundPruned();
                        if (options.Observer is not null)
                        {
                            ReportRejected(
                                options.Observer,
                                node,
                                condition,
                                new OperatorCandidate(schema.Name),
                                new PlanLengthLimit());
                        }

                        continue;
                    }

                    // The push checkpoint: the branch has passed every other check.
                    if (bounds?.CheckPush() is PlanningFailureKind pushStop)
                    {
                        return pushStop;
                    }

                    var child = node with
                    {
                        Open = kept.AddRange(standardized.Preconditions),
                        Protected = keptProtected,
                        Theta = branch.Theta,
                        Plan = node.Plan.Insert(0, standardized),
                        Nogoods = pending,
                        G = node.G + Price(standardized, branch.Theta, initialState).Value,
                        Revisits = node.Revisits + (alternative ? 1 : 0),
                    };

                    if (considerObserved is null)
                    {
                        consider(child);
                    }
                    else
                    {
                        considerObserved(
                            child, DescribeRegress(node, condition, openWithoutCondition, standardized, branch));
                    }
                }
            }
        }

        return null;
    }

    // The per-Plan-call selection tables (ADR-0008 decisions 3 and 4; design "The default
    // selection rule (consumers before suppliers)"): the fewest-candidates-first buckets, built
    // eagerly (one cheap O(n) pass each, read on every SelectConditions call), plus the
    // needs/supplies/destroys relations the consumer-first and destroyers-first tie-breaks read.
    //
    // The relations are a different shape: an O(schemas × its own lists) pass building three
    // Dictionary<_, HashSet<_>> tables, read ONLY from TieBreakScore, which SelectConditions calls
    // ONLY when more than one condition ties for fewest-candidates-first — a tie is the exception,
    // not the rule. Building them unconditionally pays a real per-call cost for search domains
    // that never need the answer (the regression the Rust port's `SelectionTables` closed via
    // `OnceCell` — see planner.rs), so this mirrors that fix: computed at most once per Plan call,
    // the first time a tie-break actually needs them, cached for every subsequent tie in the same
    // call. Plain nullable-field memoization (not Lazy<T>) is enough because a SelectionTables
    // instance never escapes one single-threaded Plan call and needs no thread safety.
    internal sealed class SelectionTables(
        IReadOnlyDictionary<(string Functor, int Arity), int> stateBuckets,
        IReadOnlyDictionary<(string Functor, int Arity), int> addEffectBuckets,
        SchemaSet schemas)
    {
        private Relations? relations;

        public IReadOnlyDictionary<(string Functor, int Arity), int> StateBuckets { get; } = stateBuckets;

        public IReadOnlyDictionary<(string Functor, int Arity), int> AddEffectBuckets { get; } = addEffectBuckets;

        public Relations Relations => relations ??= BuildRelations(schemas);
    }

    // needs[k] = every precondition key of every schema whose add list contains key k.
    // supplies[k] = every add-list key of those same schemas.
    // destroys[k] = every delete-list key of every schema whose add list contains key k —
    // supports the destroyers-first tie-break (design "Destroyers first, so they land last").
    internal sealed record Relations(
        IReadOnlyDictionary<(string Functor, int Arity), HashSet<(string Functor, int Arity)>> Needs,
        IReadOnlyDictionary<(string Functor, int Arity), HashSet<(string Functor, int Arity)>> Supplies,
        IReadOnlyDictionary<(string Functor, int Arity), HashSet<(string Functor, int Arity)>> Destroys);

    private static (string Functor, int Arity) ConditionKey(Fact fact) => (fact.Functor, fact.Arguments.Length);

    internal static SelectionTables BuildSelectionTables(State initialState, SchemaSet schemas)
    {
        var stateBuckets = BuildFunctorArityCounts(initialState.Facts);
        var addEffectBuckets = BuildFunctorArityCounts(schemas.Schemas.SelectMany(static schema => schema.PlainAdds));

        return new SelectionTables(stateBuckets, addEffectBuckets, schemas);
    }

    private static Relations BuildRelations(SchemaSet schemas)
    {
        var needs = new Dictionary<(string Functor, int Arity), HashSet<(string Functor, int Arity)>>();
        var supplies = new Dictionary<(string Functor, int Arity), HashSet<(string Functor, int Arity)>>();
        var destroys = new Dictionary<(string Functor, int Arity), HashSet<(string Functor, int Arity)>>();

        foreach (var schema in schemas.Schemas)
        {
            var preconditionKeys = schema.Preconditions.Select(ConditionKey).ToHashSet();
            var addKeys = schema.PlainAdds.Select(ConditionKey).ToHashSet();
            var deleteKeys = schema.DeleteList.Select(ConditionKey).ToHashSet();

            foreach (var key in addKeys)
            {
                AddToTable(needs, key, preconditionKeys);
                AddToTable(supplies, key, addKeys);
                AddToTable(destroys, key, deleteKeys);
            }
        }

        return new Relations(needs, supplies, destroys);

        static void AddToTable(
            Dictionary<(string Functor, int Arity), HashSet<(string Functor, int Arity)>> table,
            (string Functor, int Arity) key,
            HashSet<(string Functor, int Arity)> values)
        {
            if (!table.TryGetValue(key, out var set))
            {
                set = [];
                table[key] = set;
            }

            set.UnionWith(values);
        }
    }

    // Scores `index` against the rest of `pool` (by INDEX, not by key — two conditions in `pool`
    // can share a functor/arity key and are still separate alternatives): the size of the
    // intersection between `index`'s own-table entry and the union of every OTHER pool member's
    // other-table entry. Shared by the consumer-first score (own = needs, other = supplies) and
    // the destroyers-first score (own = destroys, other = needs) — both are the same
    // set-intersection shape over a different pair of tables and a different pool, per the
    // design.
    private static int TieBreakScore(
        ImmutableList<Fact> open,
        List<int> pool,
        int index,
        IReadOnlyDictionary<(string Functor, int Arity), HashSet<(string Functor, int Arity)>> own,
        IReadOnlyDictionary<(string Functor, int Arity), HashSet<(string Functor, int Arity)>> other)
    {
        if (!own.TryGetValue(ConditionKey(open[index]), out var ownSet))
        {
            return 0;
        }

        var unionOfOthers = new HashSet<(string Functor, int Arity)>();
        foreach (var candidate in pool)
        {
            if (candidate == index)
            {
                continue;
            }

            if (other.TryGetValue(ConditionKey(open[candidate]), out var otherSet))
            {
                unionOfOthers.UnionWith(otherSet);
            }
        }

        return ownSet.Count(unionOfOthers.Contains);
    }

    // Narrows `pool` to the subset scoring highest under `scoreOf`, breaking a score tie by
    // nothing (the caller narrows further, or falls through to canonical order) — this is the
    // "still tied on that score" set the design's next rule operates on, not a single winner.
    private static List<int> NarrowToBestScoring(
        ImmutableList<Fact> open, List<int> pool, Func<int, int> scoreOf)
    {
        // A score depends only on a condition's functor and arity: two pool members that share
        // them each still see the other, so both score against the same union. Each is computed
        // once, which matters when hundreds tie; the look-back allocates nothing.
        var scores = new int[pool.Count];
        for (var i = 0; i < pool.Count; i++)
        {
            var key = ConditionKey(open[pool[i]]);
            var earlier = 0;
            while (earlier < i && ConditionKey(open[pool[earlier]]) != key)
            {
                earlier++;
            }

            scores[i] = earlier < i ? scores[earlier] : scoreOf(pool[i]);
        }

        var best = scores.Length == 0 ? 0 : scores.Max();
        return pool.Where((_, i) => scores[i] == best).ToList();
    }

    // The final canonical pick among a (possibly singleton) surviving set: the smallest under
    // ConditionOrder.CompareConditions, by index — never by original position in open. Ties are
    // kept at their first-encountered index (matching Rust's Iterator::min_by, which returns the
    // FIRST minimal element).
    private static int CanonicalWinner(ImmutableList<Fact> open, List<int> pool)
    {
        var winner = pool[0];
        for (var i = 1; i < pool.Count; i++)
        {
            if (ConditionOrder.CompareConditions(open[pool[i]], open[winner]) < 0)
            {
                winner = pool[i];
            }
        }

        return winner;
    }

    // Fewest-candidates-first, then consumer-first, then destroyers-first, then canonical
    // (ADR-0008 decisions 3 and 4; design "The default selection rule"): default returns the
    // single winner among the conditions tied for the minimum count; with `branch` set, returns
    // every tied-best condition instead, iterated in canonical order (the destroyers-first rule
    // does not apply to branching — every tied-best condition is expanded regardless of score, so
    // the sub-order among them affects only push order, never the search outcome). Selection is a
    // function of `open`, `tables` (itself a function only of the initial state and the schemas),
    // and `branch` — never of the order conditions happen to occupy in `open` — so permuting a
    // goal's conditions cannot change the outcome (design "Condition selection does not depend on
    // goal order").
    internal static List<int> SelectConditions(ImmutableList<Fact> open, SelectionTables tables, bool branch)
    {
        // The candidate count for a condition is an upper bound — the size of its functor/arity
        // bucket in the initial state plus the number of add effects sharing that functor/arity
        // across all schemas — never an exact unification count, which would run the very
        // unifications this selection exists to avoid. Functor and arity are invariant under
        // substitution (only argument identity can change), so counts computed once at call start
        // from the raw schema/state shapes stay valid for every node.
        var counts = new int[open.Count];
        for (var i = 0; i < open.Count; i++)
        {
            var key = ConditionKey(open[i]);
            counts[i] = tables.StateBuckets.GetValueOrDefault(key) + tables.AddEffectBuckets.GetValueOrDefault(key);
        }

        var bestCount = counts.Length == 0 ? 0 : counts.Min();
        var tied = new List<int>();
        for (var i = 0; i < open.Count; i++)
        {
            if (counts[i] == bestCount)
            {
                tied.Add(i);
            }
        }

        if (tied.Count <= 1)
        {
            return tied;
        }

        if (branch)
        {
            return tied
                .OrderBy(index => index, Comparer<int>.Create((a, b) => ConditionOrder.CompareConditions(open[a], open[b])))
                .ToList();
        }

        // Consumer-first: score(c) = |needs[k(c)] ∩ ⋃ { supplies[k(c′)] : c′ tied, c′ ≠ c }| over
        // the fewest-candidates-tied set. Highest score wins; conditions still tied on this score
        // are narrowed further below rather than settled immediately.
        var relations = tables.Relations;
        var consumerTied = NarrowToBestScoring(open, tied, index => TieBreakScore(open, tied, index, relations.Needs, relations.Supplies));

        if (consumerTied.Count == 1)
        {
            return consumerTied;
        }

        // Destroyers first, so they land last (design "Destroyers first, so they land last" /
        // ADR-0008 decision 3): among conditions still tied on the consumer score, prefer one
        // whose achievers' DELETE keys intersect another (still-tied) condition's achievers'
        // PRECONDITION keys — destroyScore(c) = |destroys[k(c)] ∩ ⋃ { needs[k(c′)] : c′ ∈
        // consumerTied, c′ ≠ c} |. The pool for "another tied condition" here is consumerTied (the
        // set this rule is resolving), matching the consumer-first rule's own pattern of scoring
        // within the set being decided, not the wider fewest-candidates set. Regressing the
        // destroyer first makes its achiever the LAST plan step (regress prepends), so its
        // deletes can no longer clobber a condition still needed later in backward search —
        // without this, a deterministic tie-break can pick the destroyed side for every goal
        // order and lose a plan the old positional rule found for SOME orders (the {s, m} /
        // MakeZed / MakeAlpha counterexample).
        var destroyerTied = NarrowToBestScoring(
            open, consumerTied, index => TieBreakScore(open, consumerTied, index, relations.Destroys, relations.Needs));

        return [CanonicalWinner(open, destroyerTied)];
    }

    // --- The complete clobber check (ADR-0009; docs/designs/planner.md's "The Clobber Check") ---
    //
    // Probes `deleted` against `needed` under `theta`, discarding whatever substitution a
    // successful unification would produce — the probe never merges into the real search state,
    // which is exactly what keeps a clobber check from silently altering θ.
    //
    // "Identical under theta" (no further binding needed) is tested as `unified.Count ==
    // theta.Count` rather than full ADR-0006 structural equality — cheaper than walking every
    // binding, and exact given two invariants read directly off this codebase: `Substitution.Bind`
    // is called "only with an already-walked (unbound) variable" (its own doc comment), so every
    // bind inserts a genuinely new dictionary key and Count strictly increases; and the Fact-level
    // `Unifier.Unify` threads one `current` substitution through each argument pair, reassigning it
    // to exactly what the term-level `Unify` returns — which is the SAME substitution reference,
    // unmodified, whenever the two walked terms already match, and a freshly bound one otherwise.
    // So `unified`'s Count can only exceed `theta`'s when at least one argument pair needed a new
    // binding, and equals it exactly when none did — the same free-match-vs-binding-match test
    // EnumerateDischarges already relies on, just read off Count instead of walking bindings.
    internal static ClobberProbe ProbeClobber(Fact deleted, Fact needed, Substitution theta)
    {
        var unified = Unifier.Unify(deleted, needed, theta);
        return unified switch
        {
            null => ClobberProbe.NoClobber.Instance,
            _ when unified.Count == theta.Count => ClobberProbe.Prune.Instance,
            _ => new ClobberProbe.Constrain(new Nogood(deleted, needed)),
        };
    }

    // Rule 1 (recording): each delete effect of the candidate operator instance is probed against
    // every condition the plan still depends on — kept ∪ protected, taken as two sequences rather
    // than one pre-joined list, since the caller has both halves already and concatenating them
    // here would clone `kept` into a fresh list on every branch just to hand this method one
    // contiguous sequence. Any single Prune hit prunes the whole branch outright (a genuine
    // clobber still prunes: design Spec Deltas, "A genuine clobber still prunes") and returns the
    // needed condition it hit as `Clobbered`, which is null for a branch that survives. Otherwise every
    // Constrain hit is collected, in delete-list order × (kept, then protected) order, as the
    // design's "Expanding a node" step 3.1 specifies — that order is the push order and therefore
    // load-bearing for nodesExpanded.
    internal static (Fact? Clobbered, ImmutableList<Nogood> Nogoods) ProbeClobbers(
        ImmutableArray<Fact> deleteList, ImmutableList<Fact> kept, ImmutableList<Fact> protectedConditions, Substitution theta)
    {
        // Fast path (rule 6): an empty delete list, or no needed condition to probe it against,
        // means no nogood can ever be recorded here — skip the builder allocation entirely rather
        // than build one only to immediately convert it to the shared empty instance.
        if (deleteList.IsEmpty || (kept.IsEmpty && protectedConditions.IsEmpty))
        {
            return (null, ImmutableList<Nogood>.Empty);
        }

        // Allocated lazily, on the first Constrain hit: a delete list that unifies with nothing
        // (every probe NoClobber) is common too, and should not pay for a builder it never adds
        // to.
        ImmutableList<Nogood>.Builder? nogoods = null;
        foreach (var delete in deleteList)
        {
            foreach (var needed in kept.Concat(protectedConditions))
            {
                switch (ProbeClobber(delete, needed, theta))
                {
                    case ClobberProbe.NoClobber:
                        break;
                    case ClobberProbe.Prune:
                        return (needed, ImmutableList<Nogood>.Empty);
                    case ClobberProbe.Constrain constrain:
                        nogoods ??= ImmutableList.CreateBuilder<Nogood>();
                        nogoods.Add(constrain.Nogood);
                        break;
                }
            }
        }

        return (null, nogoods?.ToImmutable() ?? ImmutableList<Nogood>.Empty);
    }

    // Rule 2 (checking): walks `nogoods` in order under `theta` — the parent's nogoods followed by
    // any this move just recorded, per the design's "Expanding a node". `null` means the walk hit
    // a violated constraint and the child that would carry it is not pushed and consumes no
    // sequence number (the caller must check for `null` BEFORE assigning one); a non-null result
    // carries exactly the pending ones, in the same order, ready to become the child's Nogoods —
    // settled ones are silently dropped and never checked again on this branch (rule 3,
    // monotonicity: once two facts fail to unify, no further growth of θ can make them unify
    // again).
    //
    // Amendment (branch review, 2026-09-23; design "The constraint rules"): a child's pending list
    // keeps at most one nogood per equivalence class. Two nogoods are equivalent under `theta` when
    // `Deleted` walks to the same term as `Deleted` and `Needed` walks to the same term as `Needed`
    // — `theta.Apply(fact)` (Substitution's own "full replacement" method) IS that walk, so
    // structural Fact equality on the applied pair is the equivalence test. Only the first
    // occurrence in walk order is kept; later equivalents are dropped, same as a settled nogood.
    // Without this, a regress chain that survives under nogoods re-records the same constraint once
    // per chain step and the pending list grows as C(k, 2) with chain depth k — the branch review's
    // motivating regression. This changes no result and no nodesExpanded: θ only grows, and a
    // nogood's outcome under any extension of θ depends only on its facts walked under θ, so
    // equivalent nogoods are violated, settled, or pending together — keeping one of an equivalence
    // class is exactly as constraining as keeping all of it.
    //
    // Takes `nogoods` as an `ImmutableList` (not the more general `IEnumerable`) for two reasons
    // together: `Count` must be O(1), not a second enumeration, for the two fast paths below to be
    // worth having; and every caller already holds one (`SearchNode.Nogoods` itself, or the
    // pre-built concatenation `RegressMove` passes) so nothing is lost. Rule 6 — "no constraint, no
    // change" — is why the empty case matters at all: it is the path every resolve match and every
    // regress branch takes on a problem that never records one, so it must cost nothing beyond the
    // emptiness check itself, not a HashSet and a builder only to hand back the shared empty
    // instance.
    //
    // `violated` is the first violated nogood in walk order, non-null exactly when the result is null.
    internal static ImmutableList<Nogood>? CheckNogoods(
        ImmutableList<Nogood> nogoods, Substitution theta, out Nogood? violated)
    {
        violated = null;
        if (nogoods.IsEmpty)
        {
            return ImmutableList<Nogood>.Empty;
        }

        // With at most one nogood, no two can be equivalent, so the dedup set has nothing to do —
        // skip it and answer directly from the single probe outcome. This is also the common case
        // once a problem does start recording nogoods: most branches carry only their own, not yet
        // a chain long enough to have re-derived an equivalent one.
        if (nogoods.Count == 1)
        {
            var only = nogoods[0];
            switch (ProbeClobber(only.Deleted, only.Needed, theta))
            {
                case ClobberProbe.NoClobber:
                    return ImmutableList<Nogood>.Empty;
                case ClobberProbe.Prune:
                    violated = only;
                    return null;
                default:
                    // Still pending, unchanged — the input list already is the correct result, so
                    // returning it directly (rather than rebuilding a one-element copy) costs nothing.
                    return nogoods;
            }
        }

        var pending = ImmutableList.CreateBuilder<Nogood>();
        var seen = new HashSet<(Fact Deleted, Fact Needed)>();
        foreach (var nogood in nogoods)
        {
            switch (ProbeClobber(nogood.Deleted, nogood.Needed, theta))
            {
                case ClobberProbe.NoClobber:
                    break;
                case ClobberProbe.Prune:
                    violated = nogood;
                    return null;
                case ClobberProbe.Constrain:
                    if (seen.Add((theta.Apply(nogood.Deleted), theta.Apply(nogood.Needed))))
                    {
                        pending.Add(nogood);
                    }

                    break;
            }
        }

        return pending.ToImmutable();
    }

    // The check alone, for callers that need only the pending list.
    internal static ImmutableList<Nogood>? CheckNogoods(ImmutableList<Nogood> nogoods, Substitution theta) =>
        CheckNogoods(nogoods, theta, out _);

    // What the discharge walk yields: a complete branch, or a partial one it gave up.
    internal abstract record WalkedBranch(Substitution Theta);

    // One discharge outcome: the substitution after every discharge folded into this branch, and
    // the original openWithoutCondition positions it discharges — positions, not fact values, so
    // a duplicate fact elsewhere in `open` is never over-removed (design "Expanding a node" step
    // 4.1; ADR-0008 decision 1).
    internal sealed record DischargeBranch(Substitution Theta, ImmutableList<int> Discharged) : WalkedBranch(Theta);

    // A partial branch the walk gave up, standing for every completion of it: under Theta the
    // choices made so far already rule all of them out (design "Step Reuse"). Needed is the fact
    // a delete effect, or the other side of a parent's nogood, is identical to.
    internal abstract record AbandonedBranch(Substitution Theta, Fact Needed) : WalkedBranch(Theta);

    internal sealed record DeletesNeededBranch(Substitution Theta, Fact Needed) : AbandonedBranch(Theta, Needed);

    internal sealed record ViolatesConstraintBranch(Substitution Theta, Fact Needed) : AbandonedBranch(Theta, Needed);

    // Design D1/D2/D3 (ADR-0008 decision 1, amended): walk the remaining open conditions and then
    // the protected conditions, each in canonical order, carrying a substitution. `standardized`'s
    // add list is the same one `thetaPrime` was already unified against for the selected condition;
    // this enumerates what else that same instance achieves. Indices in `canonicalOrder` address
    // `openWithoutCondition` first and `protectedConditions` after it (see RegressMove).
    //
    // EVERY match forks: for each condition and each add effect that unifies with it there is a
    // branch that discharges the condition, and the branch that leaves it in place is always
    // walked, free match or not. A free discharge is a relaxation of the kept branch (same
    // substitution and plan, fewer open conditions), but relaxation does not preserve
    // groundability: the kept condition is also a binding site that a later instance can use to
    // bind a parameter that would otherwise stay free, and ADR-0005 skips an unground solution.
    // Minimal case: `Mk` (precondition `k`, adds `g` and `h(a)`) and `Sx(?x)` (adds `h(?x)` and
    // `k`), goal `[g, h(a)]`; only the branch that keeps `h(a)` open lets `Sx(?x)` bind `?x` to
    // `a`. The same holds for a protected condition.
    //
    // Two add effects that yield the same substitution for one condition collapse to one
    // discharging branch.
    //
    // A condition in `keepOnly` is kept without a fork, whatever the add list achieves (the skip
    // rule, design "Preferred Conditions and Alternatives"): only the regress of an alternative
    // has any.
    //
    // Takes the canonical-order index list precomputed by the caller (RegressMove): that order
    // depends only on the open and protected lists, which are fixed for the whole regress move, so
    // RegressMove computes it once per selected condition instead of once per (schema, add
    // effect) pair.
    //
    // A partial branch is checked when the walk reaches it (FindConflict), and yielded as
    // abandoned when no completion of it can become a node. `nogoods` are the parent's pending
    // constraints. Checking on reach, not when the alternatives are listed, keeps rejections and
    // nodes in walk order.
    //
    // The walk is depth-first and yields one branch at a time (design "Push order" step
    // 3; ADR-0019). A regress with k remaining conditions, each matched by m add effects, has up
    // to (m + 1)^k branches, and a bound has to be able to stop the regress between any two of
    // them, so the walk never holds that product: `pending` holds the unfinished alternatives
    // along one path, at most m + 1 for each condition. The work to produce the next branch is at
    // most one step of the walk for each remaining condition, whatever the number of branches. The
    // stack is explicit, so the depth the walk can reach does not use the call stack.
    internal static IEnumerable<WalkedBranch> EnumerateDischarges(
        List<int> canonicalOrder,
        OperatorSchema standardized,
        Substitution thetaPrime,
        ImmutableList<Fact> openWithoutCondition,
        ImmutableList<Fact> protectedConditions,
        ImmutableList<Nogood> nogoods,
        IReadOnlyList<int>? keepOnly = null)
    {
        // A stack: the top is the next partial branch to extend.
        var pending = new Stack<PartialBranch>();
        pending.Push(new PartialBranch(0, thetaPrime, ImmutableList<int>.Empty, Unchecked.Everything));

        while (pending.Count > 0)
        {
            var partial = pending.Pop();
            var conflict = FindConflict(
                partial, canonicalOrder, standardized, openWithoutCondition, protectedConditions, nogoods, keepOnly);
            if (conflict is not null)
            {
                yield return conflict;
                continue;
            }

            if (partial.Walked == canonicalOrder.Count)
            {
                yield return new DischargeBranch(partial.Theta, partial.Discharged);
                continue;
            }

            var index = canonicalOrder[partial.Walked];
            var remainingCondition = ConditionAt(index, openWithoutCondition, protectedConditions);

            // Evaluate EVERY add effect that unifies with `remainingCondition` — no early exit.
            Substitution? freeMatch = null;
            var bindingMatches = new List<Substitution>();

            foreach (var effect in Suppliers(standardized, keepOnly, index))
            {
                var thetaDoublePrime = Unifier.Unify(remainingCondition, effect, partial.Theta);
                if (thetaDoublePrime is null)
                {
                    continue;
                }

                if (thetaDoublePrime.Equals(partial.Theta))
                {
                    freeMatch ??= thetaDoublePrime;
                }
                else if (!bindingMatches.Any(existing => existing.Equals(thetaDoublePrime)))
                {
                    // Two different add effects can still produce the SAME resulting
                    // substitution (e.g. once an earlier discharge has already bound ?y,
                    // unifying the remaining condition against p(a) and against p(?y) yields
                    // an identical θ). Two forks holding the same (theta, discharged) are the
                    // same branch counted twice, not two alternatives.
                    bindingMatches.Add(thetaDoublePrime);
                }
            }

            // NOTE: the order is load-bearing, not cosmetic (design D3) — the SearchNode's
            // tie-break Sequence is assigned at the order Consider sees each branch in, so
            // reordering the branches changes which node wins an f tie and can change
            // NodesExpanded. Order for one condition: the free discharge, then the binding
            // discharges in add-list order, then the not-discharged branch. The choice at an
            // earlier condition is the more significant one, which depth-first gives. `pending`
            // is a stack, so the alternatives go on in reverse: the not-discharged branch first,
            // to come off last.
            var walked = partial.Walked + 1;
            var supplied = bindingMatches.Count > 0 || freeMatch is not null;

            // Keeping a condition that no add effect may supply settles nothing new: a delete
            // identical to it was already a conflict when this substitution was checked.
            pending.Push(new PartialBranch(
                walked, partial.Theta, partial.Discharged, supplied ? Unchecked.LastKept : Unchecked.Nothing));

            if (supplied)
            {
                var discharged = partial.Discharged.Add(index);
                for (var i = bindingMatches.Count - 1; i >= 0; i--)
                {
                    pending.Push(new PartialBranch(walked, bindingMatches[i], discharged, Unchecked.Everything));
                }

                if (freeMatch is not null)
                {
                    pending.Push(new PartialBranch(walked, freeMatch, discharged, Unchecked.Nothing));
                }
            }
        }
    }

    // The add effects that may discharge the condition at `index`: none when it is keep-only.
    private static ImmutableArray<Fact> Suppliers(
        OperatorSchema standardized, IReadOnlyList<int>? keepOnly, int index) =>
        keepOnly is not null && keepOnly.Contains(index) ? ImmutableArray<Fact>.Empty : standardized.PlainAdds;

    // A branch the walk has taken past the first `Walked` conditions of the canonical order. A
    // struct, so that a step of the walk allocates nothing for it: the stack holds the values.
    private readonly record struct PartialBranch(
        int Walked, Substitution Theta, ImmutableList<int> Discharged, Unchecked Unchecked);

    // What a partial branch's last choice may have settled: everything when it bound a variable
    // (or at the start of the walk), the condition just kept when it kept one an add effect could
    // supply, and otherwise nothing.
    private enum Unchecked
    {
        Nothing,
        LastKept,
        Everything,
    }

    // The first reason no completion of `partial` can become a node, or null. A delete effect is
    // identical to a condition the branch keeps, or to one still to visit that no add effect may
    // supply; or a nogood of the parent is violated. Each is permanent, because θ only grows. The
    // order is the clobber probe's (delete effects, then the node's own order of open and then
    // protected), then the nogoods'. It allocates nothing unless there is a conflict or a delete
    // effect is identical to a condition still to visit. No LINQ: it runs at every step.
    private static AbandonedBranch? FindConflict(
        PartialBranch partial,
        List<int> canonicalOrder,
        OperatorSchema standardized,
        ImmutableList<Fact> openWithoutCondition,
        ImmutableList<Fact> protectedConditions,
        ImmutableList<Nogood> nogoods,
        IReadOnlyList<int>? keepOnly)
    {
        var theta = partial.Theta;
        var deletes = standardized.DeleteList;

        if (partial.Unchecked == Unchecked.Nothing)
        {
            return null;
        }

        if (partial.Unchecked == Unchecked.LastKept)
        {
            if (deletes.IsEmpty)
            {
                return null;
            }

            var kept = ConditionAt(canonicalOrder[partial.Walked - 1], openWithoutCondition, protectedConditions);
            foreach (var deleted in deletes)
            {
                if (IsIdentical(deleted, kept, theta))
                {
                    return new DeletesNeededBranch(theta, kept);
                }
            }

            return null;
        }

        var count = openWithoutCondition.Count + protectedConditions.Count;
        foreach (var deleted in deletes)
        {
            for (var index = 0; index < count; index++)
            {
                var condition = ConditionAt(index, openWithoutCondition, protectedConditions);
                if (!IsIdentical(deleted, condition, theta))
                {
                    continue;
                }

                var needed = canonicalOrder.IndexOf(index) < partial.Walked
                    ? !partial.Discharged.Contains(index)
                    : !CanSupply(Suppliers(standardized, keepOnly, index), condition, theta);
                if (needed)
                {
                    return new DeletesNeededBranch(theta, condition);
                }
            }
        }

        if (!nogoods.IsEmpty)
        {
            foreach (var nogood in nogoods)
            {
                if (IsIdentical(nogood.Deleted, nogood.Needed, theta))
                {
                    return new ViolatesConstraintBranch(theta, nogood.Needed);
                }
            }
        }

        return null;
    }

    // The walk's index space: open positions first, then protected ones (see RegressMove).
    private static Fact ConditionAt(
        int index, ImmutableList<Fact> openWithoutCondition, ImmutableList<Fact> protectedConditions) =>
        index < openWithoutCondition.Count
            ? openWithoutCondition[index]
            : protectedConditions[index - openWithoutCondition.Count];

    private static bool CanSupply(ImmutableArray<Fact> addList, Fact condition, Substitution theta)
    {
        foreach (var effect in addList)
        {
            if (Unifier.Unify(condition, effect, theta) is not null)
            {
                return true;
            }
        }

        return false;
    }

    // Whether two facts denote the same fact under `theta`: every pair of arguments walks to the
    // same term. It is ProbeClobber's Prune outcome, tested without building a substitution.
    private static bool IsIdentical(Fact a, Fact b, Substitution theta)
    {
        if (a.Functor != b.Functor || a.Arguments.Length != b.Arguments.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Arguments.Length; i++)
        {
            if (!theta.Walk(a.Arguments[i]).Equals(theta.Walk(b.Arguments[i])))
            {
                return false;
            }
        }

        return true;
    }

    // The positions of `conditions` in canonical order, each shifted by `offset` so that open and
    // protected positions can share one index space (see RegressMove).
    private static List<int> CanonicalIndices(ImmutableList<Fact> conditions, int offset)
    {
        var order = Enumerable.Range(offset, conditions.Count).ToList();
        // Two copies of one fact rank equal; the lower position comes first.
        order.Sort((a, b) =>
        {
            var canonical = ConditionOrder.CompareConditions(conditions[a - offset], conditions[b - offset]);
            return canonical != 0 ? canonical : a.CompareTo(b);
        });
        return order;
    }

    private static Dictionary<(string Functor, int Arity), int> BuildFunctorArityCounts(IEnumerable<Fact> facts) =>
        facts
            .GroupBy(static fact => (fact.Functor, fact.Arguments.Length))
            .ToDictionary(static group => group.Key, static group => group.Count());

    // Per ADR-0005, an unground solution step is a residual, caller-reachable outcome of the
    // search — not a planner bug — so this returns a failed Result carrying an UngroundedStep
    // instead of throwing. A solution node's open list being empty proves every *open condition*
    // was accounted for; it does not prove every parameter, precondition, add fact, and delete
    // fact of every regressed schema resolved to a constant, because a regress move can bind a
    // schema's variable to one of the *goal's own* variables (see the Explore(?to) case in
    // ADR-0005 / corpus/Failures/unground-plan-step.json) rather than to anything the initial
    // state ever pins.
    //
    // The check runs in parameters → preconditions → adds → deletes order, and stops at the
    // first offending schema and the first offending item within it, so the reported diagnostic
    // is deterministic (ADR-0005).
    internal static Result<Plans.Plan, UngroundedStep> ExtractSolution(SearchNode node, Goal goal, State initialState)
    {
        var steps = ImmutableArray.CreateBuilder<PlanStep>(node.Plan.Count);
        var totalCost = 0.0;

        foreach (var schema in node.Plan)
        {
            var arguments = new Constant[schema.Parameters.Length];
            for (var i = 0; i < schema.Parameters.Length; i++)
            {
                var ungroundedParameter = GroundParameter(schema, schema.Parameters[i], node.Theta, out var argument);
                if (ungroundedParameter is not null)
                {
                    return Result.Failure<Plans.Plan, UngroundedStep>(ungroundedParameter);
                }

                arguments[i] = argument;
            }

            var ungroundedPrecondition = GroundFacts(schema, schema.Preconditions, node.Theta, out var preconditions);
            if (ungroundedPrecondition is not null)
            {
                return Result.Failure<Plans.Plan, UngroundedStep>(ungroundedPrecondition);
            }

            var ungroundedAdd = GroundFacts(schema, schema.PlainAdds, node.Theta, out var addList);
            if (ungroundedAdd is not null)
            {
                return Result.Failure<Plans.Plan, UngroundedStep>(ungroundedAdd);
            }

            var ungroundedDelete = GroundFacts(schema, schema.DeleteList, node.Theta, out var deleteList);
            if (ungroundedDelete is not null)
            {
                return Result.Failure<Plans.Plan, UngroundedStep>(ungroundedDelete);
            }

            // Two-phase cost scheme (design decision 7): g accumulated the regress-time estimate;
            // the reported step cost re-evaluates under the final, fully ground substitution.
            var cost = Price(schema, node.Theta, initialState);

            // PlanStep's constructor genuinely cannot fail here: every argument, precondition,
            // add fact, and delete fact above was just proven ground by the checks that produced
            // it, which is everything PlanStep validates. This remains an internal-invariant
            // throw, not a PlanningFailure, because — unlike the groundness check above — there
            // is no caller-reachable input that can still trip it at this point.
            steps.Add(new PlanStep(schema.Name, arguments, preconditions, addList, deleteList, cost));
            totalCost += cost.Value;
        }

        // Rule 4 ("At a solution"): a groundable solution has no pending nogood. Every Deleted is
        // a step's delete fact, just proven ground by the loop above; every Needed was an open or
        // protected condition, later resolved against a ground fact or discharged by a ground add,
        // so it is ground too. This is a defect check on the search's own invariant, not a
        // caller-reachable outcome — a pending nogood here would mean rule 2 let a violating child
        // through — so it costs nothing in release builds (ADR-0002's bug-versus-PlanningFailure
        // boundary).
        Debug.Assert(
            node.Nogoods.IsEmpty,
            $"planner bug: a groundable solution carries {node.Nogoods.Count} pending nogood(s); "
                + "rule 2 should have caught the violation before this node was ever pushed");

        return Result.Success<Plans.Plan, UngroundedStep>(new Plans.Plan(steps.MoveToImmutable(), goal, new Cost(totalCost)));
    }

    // A step's cost under the bindings so far. The arguments are made by resolving the renamed
    // parameters, which keep the names their author gave them.
    private static Cost Price(OperatorSchema schema, Substitution theta, State initialState)
    {
        if (schema.Cost is StaticCost fixedCost)
        {
            return fixedCost.Value;
        }

        var arguments = new StepArguments(schema.Parameters.Select(
            parameter => (parameter, theta.Apply(parameter) as Constant)));
        return schema.Cost.Evaluate(arguments, initialState);
    }

    private static UngroundedStep? GroundParameter(
        OperatorSchema schema, Variable parameter, Substitution theta, out Constant argument)
    {
        if (theta.Apply(parameter) is Constant constant)
        {
            argument = constant;
            return null;
        }

        argument = null!;
        return new UngroundedStep(schema.Name, $"?{parameter.Name}");
    }

    private static UngroundedStep? GroundFacts(
        OperatorSchema schema, ImmutableArray<Fact> facts, Substitution theta, out ImmutableArray<GroundFact> ground)
    {
        var builder = ImmutableArray.CreateBuilder<GroundFact>(facts.Length);
        foreach (var fact in facts)
        {
            if (!theta.Apply(fact).TryGround(out var groundFact))
            {
                ground = ImmutableArray<GroundFact>.Empty;

                // Renders `fact` (the schema's own, unsubstituted fact, generation suffix
                // stripped — Variable.ToString prints "?to#1", not "?to") the way a host authored
                // it, so the reported UngroundedStep names the symbol the way the domain's author
                // would recognize it, matching the ADR-0005 corpus scenario's assertion and
                // staying independent of the search's internal renaming scheme.
                return new UngroundedStep(schema.Name, DisplayFactWithoutGeneration(fact));
            }

            builder.Add(groundFact);
        }

        ground = builder.MoveToImmutable();
        return null;
    }

    private static string DisplayFactWithoutGeneration(Fact fact)
    {
        if (fact.Arguments.IsEmpty)
        {
            return fact.Functor;
        }

        var arguments = fact.Arguments.Select(static argument =>
            argument is Variable variable ? $"?{variable.Name}" : argument.ToString());

        return $"{fact.Functor}({string.Join(", ", arguments)})";
    }
}