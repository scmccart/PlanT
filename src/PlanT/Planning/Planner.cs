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
/// This slice of the search (Epic 04 Tasks 3–4) implements the happy path plus the clobber check:
/// the goal-already-satisfied fast path, the resolve/regress moves, fewest-candidates-first
/// condition selection, solution extraction under the two-phase cost scheme, and pruning regress
/// branches whose delete effects would destroy a condition the plan still depends on. Of the
/// performance bounds only <see cref="PlannerOptions.MaxIterations"/> is enforced —
/// <see cref="PlannerOptions.Timeout"/>, <see cref="PlannerOptions.MaxPlanLength"/>, and
/// cancellation arrive in Task 5.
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
    /// <param name="cancellationToken">
    /// Accepted for forward compatibility with Task 5's cancellation support; not yet polled by
    /// this slice of the search.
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

        void Consider(SearchNode child)
        {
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

        while (true)
        {
            if (options.MaxIterations is int maxIterations && nodesExpanded >= maxIterations)
            {
                return Result.Failure<PlanningSuccess, PlanningFailure>(new PlanningFailure(
                    PlanningFailureKind.IterationLimitReached,
                    new PlanningDiagnostics(
                        nodesExpanded,
                        options.TimeProvider.GetElapsedTime(startTimestamp),
                        bestOpen,
                        bestPlanLength,
                        planLengthBoundPruned: false)));
            }

            if (queue.Count == 0)
            {
                return Result.Failure<PlanningSuccess, PlanningFailure>(new PlanningFailure(
                    PlanningFailureKind.SearchExhausted,
                    new PlanningDiagnostics(
                        nodesExpanded,
                        options.TimeProvider.GetElapsedTime(startTimestamp),
                        bestOpen,
                        bestPlanLength,
                        planLengthBoundPruned: false)));
            }

            var node = queue.Dequeue();
            nodesExpanded++;

            if (node.Open.IsEmpty)
            {
                var plan = ExtractSolution(node, goal, initialState);
                var successDiagnostics = new PlanningDiagnostics(
                    nodesExpanded,
                    options.TimeProvider.GetElapsedTime(startTimestamp),
                    closestGoalSet: [],
                    closestPartialPlanLength: 0,
                    planLengthBoundPruned: false);

                return Result.Success<PlanningSuccess, PlanningFailure>(new PlanningSuccess(plan, successDiagnostics));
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
                    Sequence = sequence++,
                });
            }

            // Move 2: REGRESS through an operator whose add list achieves the condition. The
            // clobber check (design decision 4) is against the conditions the rest of the plan
            // still depends on — (open − c) ∪ protected — which does not vary by schema or add
            // effect, so it is computed once per node here rather than inside the inner loops.
            var neededConditions = openWithoutCondition.AddRange(node.Protected);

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

                    if (Clobbers(standardized.DeleteList, neededConditions, thetaPrime))
                    {
                        continue;
                    }

                    Consider(node with
                    {
                        Open = openWithoutCondition.AddRange(standardized.Preconditions),
                        Theta = thetaPrime,
                        Plan = node.Plan.Insert(0, standardized),
                        G = node.G + standardized.Cost.Evaluate(thetaPrime, initialState).Value,
                        Sequence = sequence++,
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

    private static Dictionary<(string Functor, int Arity), int> BuildFunctorArityCounts(IEnumerable<Fact> facts) =>
        facts
            .GroupBy(static fact => (fact.Functor, fact.Arguments.Length))
            .ToDictionary(static group => group.Key, static group => group.Count());

    // Groundness is an invariant here, not a runtime check (design decision 8): a solution node's
    // open list is empty, and every schema reaching this point standardized apart from a
    // SchemaSet-validated original, whose effect variables are all reachable from its parameters
    // and preconditions — which in turn only ever bind through resolve/regress against ground
    // facts. A TryGround failure here means that invariant broke: a planner bug, so it throws
    // rather than returning a PlanningFailure.
    private static Plans.Plan ExtractSolution(SearchNode node, Goal goal, State initialState)
    {
        var steps = ImmutableArray.CreateBuilder<PlanStep>(node.Plan.Count);
        var totalCost = 0.0;

        foreach (var schema in node.Plan)
        {
            var arguments = new Constant[schema.Parameters.Length];
            for (var i = 0; i < schema.Parameters.Length; i++)
            {
                arguments[i] = GroundParameter(schema, schema.Parameters[i], node.Theta);
            }

            var preconditions = GroundFacts(schema, schema.Preconditions, node.Theta, "precondition");
            var addList = GroundFacts(schema, schema.AddList, node.Theta, "add effect");
            var deleteList = GroundFacts(schema, schema.DeleteList, node.Theta, "delete effect");

            // Two-phase cost scheme (design decision 7): g accumulated the regress-time estimate;
            // the reported step cost re-evaluates under the final, fully ground substitution.
            var cost = schema.Cost.Evaluate(node.Theta, initialState);

            steps.Add(new PlanStep(schema.Name, arguments, preconditions, addList, deleteList, cost));
            totalCost += cost.Value;
        }

        return new Plans.Plan(steps.MoveToImmutable(), goal, new Cost(totalCost));
    }

    private static Constant GroundParameter(OperatorSchema schema, Variable parameter, Substitution theta) =>
        theta.Apply(parameter) as Constant
        ?? throw new InvalidOperationException(
            $"Planner bug: parameter '{parameter}' of schema '{schema.Name}' did not ground under the final substitution.");

    private static ImmutableArray<GroundFact> GroundFacts(
        OperatorSchema schema, ImmutableArray<Fact> facts, Substitution theta, string listKind)
    {
        var builder = ImmutableArray.CreateBuilder<GroundFact>(facts.Length);
        foreach (var fact in facts)
        {
            if (!theta.Apply(fact).TryGround(out var ground))
            {
                throw new InvalidOperationException(
                    $"Planner bug: {listKind} '{fact}' of schema '{schema.Name}' did not ground under the final substitution.");
            }

            builder.Add(ground);
        }

        return builder.MoveToImmutable();
    }
}