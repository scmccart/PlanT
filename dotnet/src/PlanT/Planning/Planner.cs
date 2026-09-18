using System.Collections.Immutable;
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

        // One O(n) pass each, computed once for the whole search (design decision 5's condition
        // selection is an upper-bound estimate, not an exact unification count).
        var stateBuckets = BuildFunctorArityCounts(initialState.Facts);
        var addEffectBuckets = BuildFunctorArityCounts(schemas.Schemas.SelectMany(static schema => schema.AddList));

        var sequence = 0L;
        var root = new SearchNode(
            Open: ImmutableList.CreateRange(goal.Conditions),
            Protected: ImmutableList<Fact>.Empty,
            Theta: Substitution.Empty,
            Plan: ImmutableList<OperatorSchema>.Empty,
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

        PlanningDiagnostics BuildDiagnostics(int expanded, IEnumerable<Fact> closestGoalSet, int closestPartialPlanLength) =>
            new(
                expanded,
                options.TimeProvider.GetElapsedTime(startTimestamp),
                closestGoalSet,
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

            var condition = SelectCondition(node.Open, stateBuckets, addEffectBuckets);
            var openWithoutCondition = node.Open.Remove(condition);

            // Move 1: RESOLVE against the initial state — the condition moves open → protected.
            foreach (var match in initialState.Match(condition, node.Theta, options.CandidateOrdering))
            {
                Consider(node with
                {
                    Open = openWithoutCondition,
                    Protected = node.Protected.Add(condition),
                    Theta = match.Bindings,
                });
            }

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

                foreach (var branch in EnumerateDischarges(standardized, thetaPrime, openWithoutCondition))
                {
                    var discharged = branch.Discharged.ToHashSet();

                    // The open conditions this instance did NOT discharge — open − selected −
                    // discharged — by original position, so a duplicate fact in `open` is
                    // never over-removed just because one occurrence was discharged.
                    var kept = ImmutableList.CreateRange(
                        openWithoutCondition.Where((_, index) => !discharged.Contains(index)));

                    var neededConditions = kept.AddRange(node.Protected);

                    // Clobber check: probe unifications are discarded, never merged into θ.
                    if (Clobbers(standardized.DeleteList, neededConditions, branch.Theta))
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
                        G = node.G + standardized.Cost.Evaluate(branch.Theta, initialState).Value,
                    });
                }
            }
        }
    }

    // Fewest-candidates-first (design decision 5): the candidate count for a condition is an
    // upper bound — the size of its functor/arity bucket in the initial state plus the number of
    // add effects sharing that functor/arity across all schemas — never an exact unification
    // count, which would run the very unifications this selection exists to avoid. Functor and
    // arity are invariant under substitution (only argument identity can change), so the counts
    // computed once at call start from the raw schema/state shapes stay valid for every node; no
    // per-node re-application of θ is needed. Ties keep the earliest condition in open, which is
    // deterministic without adding another ordering knob.
    private static Fact SelectCondition(
        ImmutableList<Fact> open,
        IReadOnlyDictionary<(string Functor, int Arity), int> stateBuckets,
        IReadOnlyDictionary<(string Functor, int Arity), int> addEffectBuckets)
    {
        var bestIndex = 0;
        var bestCount = int.MaxValue;

        for (var i = 0; i < open.Count; i++)
        {
            var key = (open[i].Functor, open[i].Arguments.Length);
            var count = stateBuckets.GetValueOrDefault(key) + addEffectBuckets.GetValueOrDefault(key);

            if (count < bestCount)
            {
                bestCount = count;
                bestIndex = i;
            }
        }

        return open[bestIndex];
    }

    // The clobber check (design decision 4; docs/designs/planner.md's "The Clobber Check"): each
    // delete effect of the candidate operator is unified against every condition the plan still
    // depends on, as a probe only — the substitution a successful probe would produce is
    // discarded here, never merged into θ′, which is exactly what keeps a clobber check from
    // silently altering the real search state. Any single hit prunes the whole branch. This is
    // sound but conservative by design: a delete effect that is merely unifiable with a needed
    // condition is rejected even if the two would ultimately bind to different objects —
    // disequality constraints that would let a planner tell those cases apart are deferred.
    private static bool Clobbers(
        ImmutableArray<Fact> deleteList, IEnumerable<Fact> neededConditions, Substitution theta)
    {
        foreach (var delete in deleteList)
        {
            foreach (var needed in neededConditions)
            {
                if (Unifier.Unify(delete, needed, theta) is not null)
                {
                    return true;
                }
            }
        }

        return false;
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
    // Early-exiting on the first free match is unsound: the clobber check probes the substitution
    // as it stands, so the free branch, being the least-bound, is the most exposed to conservative
    // pruning, and adding an add effect could then reduce the reachable plan set. Every add effect
    // of the instance that unifies with the condition is therefore evaluated, and every
    // binding-introducing one forks its own branch — one per effect, per the design — whether or
    // not a free match was also found. Where NO match is free, the not-discharged branch is
    // retained too, which is what keeps `[p(?x), q(a)]` reachable (design Spec Deltas, "A forced
    // binding does not destroy the only plan").
    internal static List<DischargeBranch> EnumerateDischarges(
        OperatorSchema standardized, Substitution thetaPrime, ImmutableList<Fact> openWithoutCondition)
    {
        var canonicalOrder = Enumerable.Range(0, openWithoutCondition.Count).ToList();
        canonicalOrder.Sort((a, b) =>
            ConditionOrder.CompareConditions(openWithoutCondition[a], openWithoutCondition[b]));

        var branches = new List<DischargeBranch> { new(thetaPrime, ImmutableList<int>.Empty) };

        foreach (var index in canonicalOrder)
        {
            var remainingCondition = openWithoutCondition[index];
            var nextBranches = new List<DischargeBranch>(branches.Count);

            foreach (var branch in branches)
            {
                // Evaluate EVERY add effect that unifies with `remainingCondition` — no early
                // exit. A schema whose add list holds both p(a) and p(?y), deleting d(?y),
                // demonstrates why: discharging p(a) for free leaves ?y unbound, so a needed
                // d(?y)/d(c) probe prunes the branch, while the bound alternative ?y ↦ a makes the
                // same probe fail and survives. Every binding-introducing effect therefore still
                // forks its own branch even once a free match is found.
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
    private static Result<Plans.Plan, UngroundedStep> ExtractSolution(SearchNode node, Goal goal, State initialState)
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