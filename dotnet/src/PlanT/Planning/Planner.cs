using System.Collections.Immutable;
using System.Diagnostics;
using System.Linq;
using System.Threading;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Plans;
using PlanT.States;
using PlanT.Terms;
using PlanT.Unification;

namespace PlanT.Planning;

/// <summary>
/// The regressive A* planner: <see cref="Plan"/> is the single entry point, searching backward
/// from a goal toward the initial state exactly as docs/designs/planner.md's pseudocode
/// describes — resolve against the initial state, regress through standardized-apart operator
/// schemas, prepending each instantiated step so the final plan is already in execution order.
/// A static pure function: every piece of search state (the open list, the node sequence
/// counter, the elapsed-time stopwatch) is local to one call, so concurrent calls need no
/// locking (design decision 1).
/// </summary>
/// <remarks>
/// This slice of the search (Epic 04 Tasks 3–5) implements the happy path, the clobber check, and
/// every bound: the goal-already-satisfied fast path, the resolve/regress moves,
/// fewest-candidates-first condition selection, solution extraction under the two-phase cost
/// scheme, pruning regress branches whose delete effects would destroy a condition the plan still
/// depends on, and the per-expansion checkpoint — <see cref="PlannerOptions.MaxIterations"/>,
/// <see cref="PlannerOptions.Timeout"/>, <see cref="PlannerOptions.MaxPlanLength"/> (as branch
/// pruning), and cooperative cancellation — each exiting as a distinct
/// <see cref="PlanningFailureKind"/> carrying full diagnostics.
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
    /// Per-call bounds, heuristic, and candidate ordering; <see langword="null"/> uses
    /// <see cref="PlannerOptions"/>'s defaults.
    /// </param>
    /// <param name="cancellationToken">
    /// Polled at the same per-expansion checkpoint as every other bound. Per ADR-0002, a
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

        // Design decision 9: goal-already-satisfied fast path — an empty plan, trivially.
        if (goal.IsSatisfiedBy(initialState, out _))
        {
            var fastPathDiagnostics = new PlanningDiagnostics(
                nodesExpanded: 0,
                elapsed: options.TimeProvider.GetElapsedTime(startTimestamp),
                closestGoalSet: [],
                closestPartialPlanLength: 0,
                planLengthBoundPruned: false);

            return Result.Success<PlanningSuccess, PlanningFailure>(
                new PlanningSuccess(new Plans.Plan([], goal, new Cost(0)), fastPathDiagnostics));
        }

        // One O(n) pass each, computed once for the whole search: fewest-candidates-first
        // condition selection is an upper-bound estimate, not an exact unification count.
        // SelectionTables additionally carries the needs/supplies relation the consumer-first
        // tie-break reads and the destroys relation the destroyers-first tie-break reads — also
        // one pass, never rebuilt per node (design "The default selection rule").
        var tables = BuildSelectionTables(initialState, schemas);

        var sequence = 0L;
        var root = new SearchNode(
            Open: ImmutableList.CreateRange(goal.Conditions),
            Protected: ImmutableList<Fact>.Empty,
            Theta: Substitution.Empty,
            Plan: ImmutableList<OperatorSchema>.Empty,
            Nogoods: ImmutableList<Nogood>.Empty,
            G: 0,
            Sequence: sequence++);

        var queue = new PriorityQueue<SearchNode, (double F, long Sequence)>();
        var rootH = options.Heuristic(root.Open, root.Theta, initialState);
        queue.Enqueue(root, (root.G + rootH, root.Sequence));

        // Diagnostics track the best node seen so far — lowest heuristic estimate, ties broken
        // by lowest f — across every node ever pushed, root included, so a bound trip still
        // reports how close the search got.
        var bestOpen = root.Open;
        var bestPlanLength = root.Plan.Count;
        var bestH = rootH;
        var bestF = root.G + rootH;

        // Set by the MaxPlanLength regress-time prune below; flows into every diagnostics
        // snapshot from that point on (design decision 3), so a SearchExhausted alongside this
        // flag means "no plan within the cap", not "provably no plan at all".
        var planLengthBoundPruned = false;

        // Design "Diagnostics do not leak goal order": sorted into the canonical order at the one
        // reporting boundary, so two goal orders' ClosestGoalSet compare element-for-element
        // identical even though bestOpen is tracked unsorted in Consider below.
        PlanningDiagnostics BuildDiagnostics(int expanded, IEnumerable<Fact> closestGoalSet, int closestPartialPlanLength) =>
            new(
                expanded,
                options.TimeProvider.GetElapsedTime(startTimestamp),
                closestGoalSet.OrderBy(static fact => fact, Comparer<Fact>.Create(ConditionOrder.CompareConditions)),
                closestPartialPlanLength,
                planLengthBoundPruned);

        void Consider(SearchNode candidate)
        {
            var child = candidate with { Sequence = sequence++ };
            var h = options.Heuristic(child.Open, child.Theta, initialState);
            var f = child.G + h;
            queue.Enqueue(child, (f, child.Sequence));

            if (h < bestH || (h == bestH && f < bestF))
            {
                bestH = h;
                bestF = f;
                bestOpen = child.Open;
                bestPlanLength = child.Plan.Count;
            }
        }

        var nodesExpanded = 0;

        // The first solution node whose extraction failed to ground, if any, and that node's step
        // count. Surfaces only when the queue empties; a tripped bound (cancellation, iteration
        // limit, timeout) carries no payload even if this is set, because the search stopped
        // before proving no groundable solution exists.
        UngroundedStep? firstUngrounded = null;
        var firstUngroundedPlanLength = 0;

        while (true)
        {
            // Checkpoint order (design decision 3 / ADR-0002), pinned: cancellation outranks the
            // passive bounds — a host's explicit stop signal always wins, even over an
            // already-tripped iteration cap.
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

            if (queue.Count == 0)
            {
                if (firstUngrounded is null)
                {
                    return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.Of(
                        PlanningFailureKind.SearchExhausted,
                        BuildDiagnostics(nodesExpanded, bestOpen, bestPlanLength)));
                }

                // Exhaustion with a skipped unground solution is not proof of absence — a plan
                // shape reached the goal but could not be instantiated — so it reports
                // UngroundPlanStep with that first payload instead of SearchExhausted. Nodes
                // expanded and elapsed are the exhaustion snapshot; the closest goal set and
                // partial plan length describe the first skipped solution node (empty open set,
                // its own step count) rather than best-node tracking, which can tie a solution
                // node with the regressed node that produced it and keep the latter.
                return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.UngroundPlanStep(
                    BuildDiagnostics(nodesExpanded, closestGoalSet: [], firstUngroundedPlanLength),
                    firstUngrounded));
            }

            var node = queue.Dequeue();
            nodesExpanded++;

            if (node.Open.IsEmpty)
            {
                var extraction = ExtractSolution(node, goal, initialState);
                if (extraction.IsSuccess)
                {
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

                continue;
            }

            // Tied-best open condition(s): one by default (the consumer-first / destroyers-first
            // rule), every tied-best one when PlannerOptions.BranchOverTiedConditions is set. Each
            // selected condition branches on both the RESOLVE move (against the initial state)
            // and the REGRESS move (through every schema).
            foreach (var conditionIndex in SelectConditions(node.Open, tables, options.BranchOverTiedConditions))
            {
                var condition = node.Open[conditionIndex];
                var openWithoutCondition = node.Open.RemoveAt(conditionIndex);

                // Move 1: RESOLVE against the initial state.
                ResolveMove(node, condition, openWithoutCondition, initialState, options, Consider);

                // Move 2: REGRESS through an operator whose add list achieves the condition.
                RegressMove(
                    node,
                    condition,
                    openWithoutCondition,
                    initialState,
                    schemas,
                    options,
                    reportPlanLengthBoundPruned: () => planLengthBoundPruned = true,
                    Consider);
            }
        }
    }

    // Move 1: RESOLVE against the initial state — the condition moves open → protected. A resolve
    // introduces no new nogoods of its own (rule 1 only fires on a regress move's delete list); it
    // only ever narrows θ, so rule 2 checks the parent's nogoods alone under the resolve's θ′
    // (design "Expanding a node" step 2). A violated child is not pushed and — critically —
    // consumes no sequence number, so the check must run before <paramref name="consider"/> (which
    // assigns one in production). A free-standing method (rather than staying inlined in
    // <see cref="Plan"/>) so the no-sequence-number-on-violation invariant can be probed directly
    // in tests, mirroring the Rust port's `resolve_move` and this file's own `RegressMove`.
    internal static void ResolveMove(
        SearchNode node,
        Fact condition,
        ImmutableList<Fact> openWithoutCondition,
        State initialState,
        PlannerOptions options,
        Action<SearchNode> consider)
    {
        foreach (var match in initialState.Match(condition, node.Theta, options.CandidateOrdering))
        {
            var thetaPrime = match.Bindings;
            var pending = CheckNogoods(node.Nogoods, thetaPrime);
            if (pending is null)
            {
                continue;
            }

            consider(node with
            {
                Open = openWithoutCondition,
                Protected = node.Protected.Add(condition),
                Theta = thetaPrime,
                Nogoods = pending,
            });
        }
    }

    // Move 2: REGRESS through an operator whose add list achieves the condition. Per ADR-0008
    // decision 1, a regress discharges every open condition the chosen instance's add list
    // achieves, not only the selected one — EnumerateDischarges walks the remaining open
    // conditions in the canonical order and yields one branch per reachable
    // (substitution, discharged-set) pair. The clobber check (design decision 4 / ADR-0008
    // decision 2) is therefore run per branch, against
    // (open − selected − discharged) ∪ protected under that branch's post-discharge
    // substitution — it varies by schema, add effect, AND discharge branch now, so it can
    // no longer be hoisted out of the inner loops the way the pre-Epic-14 version hoisted it.
    // A free-standing method (rather than staying inlined in <see cref="Plan"/>) so discharge
    // mechanics can be probed directly in tests, mirroring the Rust port's `regress_move`.
    // <paramref name="consider"/> is the caller's queue-and-diagnostics hook (production) or a
    // plain child collector (tests); <paramref name="reportPlanLengthBoundPruned"/> is invoked
    // once per pruned branch, matching the production flag it flows into.
    internal static void RegressMove(
        SearchNode node,
        Fact condition,
        ImmutableList<Fact> openWithoutCondition,
        State initialState,
        SchemaSet schemas,
        PlannerOptions options,
        Action reportPlanLengthBoundPruned,
        Action<SearchNode> consider)
    {
        // The canonical-order walk EnumerateDischarges needs is a function of
        // `openWithoutCondition` alone (design "Expanding a node" step 4.1) — invariant across
        // every (schema, add effect) pair below, so it is computed once per selected condition
        // here rather than re-sorted inside the innermost loop.
        var canonicalOrder = Enumerable.Range(0, openWithoutCondition.Count).ToList();
        canonicalOrder.Sort((a, b) =>
            ConditionOrder.CompareConditions(openWithoutCondition[a], openWithoutCondition[b]));

        foreach (var schema in schemas.Schemas)
        {
            var standardized = schema.StandardizeApart();
            foreach (var effect in standardized.AddList)
            {
                var thetaPrime = Unifier.Unify(condition, effect, node.Theta);
                if (thetaPrime is null)
                {
                    continue;
                }

                foreach (var branch in EnumerateDischarges(canonicalOrder, standardized, thetaPrime, openWithoutCondition))
                {
                    // The open conditions this instance did NOT discharge — open − selected −
                    // discharged — by original position, so a duplicate fact in `open` is
                    // never over-removed just because one occurrence was discharged.
                    // `branch.Discharged` is at most a handful of indices (one per remaining open
                    // condition this instance's add list achieves), so a linear Contains scan
                    // over the small, duplicate-free ImmutableList is cheaper than hashing into a
                    // fresh HashSet for a set this small (mirrors the Rust port's
                    // `enumerate_discharges`).
                    var kept = ImmutableList.CreateRange(
                        openWithoutCondition.Where((_, index) => !branch.Discharged.Contains(index)));

                    // Clobber check, step 3.1 (rule 1, recording): probe unifications are
                    // discarded, never merged into θ. The conditions the plan still depends on are
                    // kept ∪ protected, probed in that order (design "Expanding a node" step 3.1)
                    // — load-bearing for nodesExpanded. A must-equal hit prunes the branch
                    // outright; anything merely unifiable is collected as a new Nogood instead of
                    // pruning (ADR-0009 — this is the epic's whole point: the branch survives,
                    // constrained).
                    var (pruned, newNogoods) = ProbeClobbers(standardized.DeleteList, kept, node.Protected, branch.Theta);
                    if (pruned)
                    {
                        continue;
                    }

                    // Step 3.2 (rule 2, checking): the parent's nogoods, then this move's newly
                    // recorded ones, in that order, under the branch's post-discharge θ″ — before
                    // the plan-length check, so PlanLengthBoundPruned is set only for a branch that
                    // was otherwise valid, never for one a constraint already rules out. A violated
                    // child is not pushed and consumes no sequence number. `AddRange` is skipped
                    // entirely when this regress recorded nothing new (the common case on a
                    // problem with few or no delete effects): `node.Nogoods` already IS the correct
                    // combined list in that case, so concatenating would only clone it for no
                    // reason.
                    var combinedNogoods = newNogoods.IsEmpty ? node.Nogoods : node.Nogoods.AddRange(newNogoods);
                    var pending = CheckNogoods(combinedNogoods, branch.Theta);
                    if (pending is null)
                    {
                        continue;
                    }

                    // MaxPlanLength prunes the branch rather than aborting the call (design
                    // decision 3): a plan of exactly the cap length is legal, so the check is
                    // on the length the child WOULD have, one step longer than its parent.
                    if (options.MaxPlanLength is int maxPlanLength && node.Plan.Count + 1 > maxPlanLength)
                    {
                        reportPlanLengthBoundPruned();
                        continue;
                    }

                    consider(node with
                    {
                        Open = kept.AddRange(standardized.Preconditions),
                        Theta = branch.Theta,
                        Plan = node.Plan.Insert(0, standardized),
                        Nogoods = pending,
                        G = node.G + standardized.Cost.Evaluate(branch.Theta, initialState).Value,
                    });
                }
            }
        }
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
        var addEffectBuckets = BuildFunctorArityCounts(schemas.Schemas.SelectMany(static schema => schema.AddList));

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
            var addKeys = schema.AddList.Select(ConditionKey).ToHashSet();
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
    private static List<int> NarrowToBestScoring(List<int> pool, Func<int, int> scoreOf)
    {
        // Scored once per pool element (not twice — once to find the max, again to filter):
        // scoreOf is TieBreakScore, which itself rebuilds a union-of-others set per call, so
        // evaluating it twice per element would double the tie-break work for no benefit.
        var scores = pool.Select(scoreOf).ToArray();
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
        var consumerTied = NarrowToBestScoring(tied, index => TieBreakScore(open, tied, index, relations.Needs, relations.Supplies));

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
            consumerTied, index => TieBreakScore(open, consumerTied, index, relations.Destroys, relations.Needs));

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
    // clobber still prunes: design Spec Deltas, "A genuine clobber still prunes"). Otherwise every
    // Constrain hit is collected, in delete-list order × (kept, then protected) order, as the
    // design's "Expanding a node" step 3.1 specifies — that order is the push order and therefore
    // load-bearing for nodesExpanded.
    internal static (bool Pruned, ImmutableList<Nogood> Nogoods) ProbeClobbers(
        ImmutableArray<Fact> deleteList, ImmutableList<Fact> kept, ImmutableList<Fact> protectedConditions, Substitution theta)
    {
        // Fast path (rule 6): an empty delete list, or no needed condition to probe it against,
        // means no nogood can ever be recorded here — skip the builder allocation entirely rather
        // than build one only to immediately convert it to the shared empty instance.
        if (deleteList.IsEmpty || (kept.IsEmpty && protectedConditions.IsEmpty))
        {
            return (false, ImmutableList<Nogood>.Empty);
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
                        return (true, ImmutableList<Nogood>.Empty);
                    case ClobberProbe.Constrain constrain:
                        nogoods ??= ImmutableList.CreateBuilder<Nogood>();
                        nogoods.Add(constrain.Nogood);
                        break;
                }
            }
        }

        return (false, nogoods?.ToImmutable() ?? ImmutableList<Nogood>.Empty);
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
    internal static ImmutableList<Nogood>? CheckNogoods(ImmutableList<Nogood> nogoods, Substitution theta)
    {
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
            return ProbeClobber(only.Deleted, only.Needed, theta) switch
            {
                ClobberProbe.NoClobber => ImmutableList<Nogood>.Empty,
                ClobberProbe.Prune => null,
                // Still pending, unchanged — the input list already is the correct result, so
                // returning it directly (rather than rebuilding a one-element copy) costs nothing.
                _ => nogoods,
            };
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

    // One discharge outcome: the substitution after every discharge folded into this branch, and
    // the original openWithoutCondition positions it discharges — positions, not fact values, so
    // a duplicate fact elsewhere in `open` is never over-removed (design "Expanding a node" step
    // 4.1; ADR-0008 decision 1).
    internal sealed record DischargeBranch(Substitution Theta, ImmutableList<int> Discharged);

    // ADR-0008 decision 1 (amended) / design "Expanding a node" step 4.1: walk the remaining open
    // conditions in the canonical order, carrying a substitution, and fork only where a discharge
    // would introduce a binding. `standardized`'s add list is the same one `thetaPrime` was
    // already unified against for the selected condition; this enumerates what else that same
    // instance achieves.
    //
    // A free match (θ″ = θ, per Substitution's ADR-0006 walked-resolution equality) suppresses
    // only the not-discharged branch for that condition — it does NOT dominate a
    // binding-introducing discharge of the same condition through a different add effect.
    // Early-exiting on the first free match is unsound even under the complete clobber check
    // (ADR-0009): the free branch is no longer PRUNED by a clobber probe the way it was before
    // Epic 16 (a merely-unifiable delete now survives under a Nogood instead), but it can still
    // end UNGROUND, and only a binding-introducing fork of the same condition grounds the plan.
    // Minimal case (design "What the spike measured", "Is the free-match binding fork still
    // needed?"): schema `Act(?y)` adds `g`, `p(a)`, `p(?y)`; goal `[g, p(a)]`. The free discharge
    // through `p(a)` leaves `?y` unbound forever; only the fork through `p(?y)` grounds the plan as
    // `Act(a)`. Every add effect of the instance that unifies with the condition is therefore
    // evaluated, and every binding-introducing one forks its own branch — one per effect, per the
    // design — whether or not a free match was also found. Where NO match is free, the
    // not-discharged branch is retained too, which is what keeps `[p(?x), q(a)]` reachable (design
    // Spec Deltas, "A forced binding does not destroy the only plan").
    // Takes the canonical-order index list precomputed by the caller (RegressMove): that order
    // depends only on `openWithoutCondition`, which is fixed for the whole regress move, so
    // RegressMove computes it once per selected condition instead of once per (schema, add
    // effect) pair.
    internal static List<DischargeBranch> EnumerateDischarges(
        List<int> canonicalOrder,
        OperatorSchema standardized,
        Substitution thetaPrime,
        ImmutableList<Fact> openWithoutCondition)
    {
        var branches = new List<DischargeBranch> { new(thetaPrime, ImmutableList<int>.Empty) };

        foreach (var index in canonicalOrder)
        {
            var remainingCondition = openWithoutCondition[index];
            var nextBranches = new List<DischargeBranch>(branches.Count);

            foreach (var branch in branches)
            {
                // Evaluate EVERY add effect that unifies with `remainingCondition` — no early
                // exit. ADR-0008 decision 1 (amended): a free match's dominance is over the
                // not-discharged alternative alone, not over a binding-introducing discharge of
                // the same condition through a DIFFERENT add effect. Stopping at the first free
                // match can still lose plans under the complete check (ADR-0009): the free branch
                // is no longer pruned by a merely-unifiable clobber probe, but it can leave a
                // parameter unbound forever, where only a binding-introducing alternative grounds
                // the plan. A schema whose add list holds both p(a) and p(?y) demonstrates it (the
                // `Act(?y)` case above): discharging p(a) for free leaves ?y unbound, so the plan
                // is skipped as unground, while the bound alternative ?y ↦ a grounds it. Every
                // binding-introducing effect therefore still forks its own branch even once a free
                // match is found.
                Substitution? freeMatch = null;
                var bindingMatches = new List<Substitution>();

                foreach (var effect in standardized.AddList)
                {
                    var thetaDoublePrime = Unifier.Unify(remainingCondition, effect, branch.Theta);
                    if (thetaDoublePrime is null)
                    {
                        continue;
                    }

                    if (thetaDoublePrime.Equals(branch.Theta))
                    {
                        freeMatch ??= thetaDoublePrime;
                    }
                    else if (!bindingMatches.Any(existing => existing.Equals(thetaDoublePrime)))
                    {
                        // Two different add effects can still produce the SAME resulting
                        // substitution (e.g. once an earlier discharge has already bound ?y,
                        // unifying the remaining condition against p(a) and against p(?y) yields
                        // an identical θ). ADR-0008 decision 1 forks "once per effect" meaning once
                        // per distinct alternative — two forks holding the same (theta, discharged)
                        // are the same branch counted twice, not two alternatives, and would
                        // inflate the very node counts this epic is gated on.
                        bindingMatches.Add(thetaDoublePrime);
                    }
                }

                // NOTE: push order here is load-bearing, not cosmetic — the SearchNode's tie-break
                // Sequence is assigned at the order Consider sees each branch in, so reordering
                // these pushes (even to a logically-equivalent form) changes which node wins an f
                // tie and can change NodesExpanded. Keep the free-branch push (when present) ahead
                // of the binding-match pushes; only the free-vs-not-discharged tail differs.
                if (freeMatch is not null)
                {
                    // The free discharge dominates the not-discharged alternative alone (same
                    // substitution, strictly smaller open set), so that one branch is not emitted
                    // — but every binding-introducing match still forks its own branch alongside
                    // it.
                    nextBranches.Add(new DischargeBranch(freeMatch, branch.Discharged.Add(index)));

                    foreach (var theta in bindingMatches)
                    {
                        nextBranches.Add(new DischargeBranch(theta, branch.Discharged.Add(index)));
                    }
                }
                else
                {
                    foreach (var theta in bindingMatches)
                    {
                        nextBranches.Add(new DischargeBranch(theta, branch.Discharged.Add(index)));
                    }

                    nextBranches.Add(branch);
                }
            }

            branches = nextBranches;
        }

        return branches;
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

            var ungroundedAdd = GroundFacts(schema, schema.AddList, node.Theta, out var addList);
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
            var cost = schema.Cost.Evaluate(node.Theta, initialState);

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