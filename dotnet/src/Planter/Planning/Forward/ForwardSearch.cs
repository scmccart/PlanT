using System.Linq;
using System.Threading;

using Planter.Goals;
using Planter.Numbers;
using Planter.Operators;
using Planter.Plans;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

namespace Planter.Planning.Forward;

// What tests change. Planning calls use the default.
internal readonly record struct Tuning(bool DetectAlike, int CutOff)
{
    // Interchangeable objects are grouped, and an estimate in a model that computes looks as far as
    // the implementations agree.
    public static Tuning Default => new(DetectAlike: true, ComputingModel.DefaultCutOff);
}

// Forward progression, the search behind the forward and forwardFast strategies, as "Forward
// Progression" in docs/designs/planner.md specifies it. Problem lists the ground steps, Estimator
// prices what is still to be done, AlikeObjects finds the interchangeable objects, and this class
// runs A* over the states. It knows the steps and the estimates through a StepModel: ListedModel
// when setup has listed every step, or ComputingModel when some operator adds a sum and steps are
// made as the search needs them. Every order in which something is tried is part of the contract
// that the implementations share, because it decides node counts.
internal sealed class ForwardSearch
{
    private readonly StepModel _model;
    private readonly PlannerOptions _options;
    private readonly Planner.SearchBounds _bounds;
    private readonly List<Node> _nodes = [];
    private readonly PriorityQueue<int, Entry> _queue = new(Comparer<Entry>.Create(Entry.Compare));

    // The changeable facts of each state met, ascending.
    private readonly List<int[]> _states = [];
    private readonly Dictionary<int[], int> _stateIds = new(IntArrayComparer.Instance);

    // The routes to each state that no other known route is as good as.
    private readonly List<List<Route>> _routes = [];

    private int _nodesExpanded;
    private bool _planLengthBoundPruned;

    // The expanded state with the fewest goal conditions that no fact meets, or the start state.
    private List<int> _closestMissing = [];
    private int _closestLength;

    private ForwardSearch(StepModel model, PlannerOptions options, Planner.SearchBounds bounds)
    {
        _model = model;
        _options = options;
        _bounds = bounds;
    }

    // A queued node. A link belongs to the node: a later route to the parent's state does not
    // change it. Settled says whether H has been worked out for this state, rather than carried over
    // from the parent.
    private record struct Node(int State, double G, double H, bool Settled, int Length, (int Parent, Step Step)? From);

    // Queue order: smallest g + h, then smallest h, then the most recently created node.
    // Internal so that a test can pin the queue's order.
    internal readonly record struct Entry(double F, double H, int Node)
    {
        public static int Compare(Entry a, Entry b)
        {
            var byF = a.F.CompareTo(b.F);
            if (byF != 0)
            {
                return byF;
            }

            var byH = a.H.CompareTo(b.H);
            return byH != 0 ? byH : b.Node.CompareTo(a.Node);
        }
    }

    private readonly record struct Route(double G, int Length);

    // Adds two costs. A sum that passes the largest double is the largest double (design "Planning
    // Strategies"), so no call fails on a step that no plan uses.
    public static double AddCapped(double a, double b) => Math.Min(a + b, double.MaxValue);

    // Plans with forward progression, for a goal that does not already hold. Only tests pass a
    // tuning.
    public static Result<PlanningSuccess, PlanningFailure> Plan(
        State initialState,
        SchemaSet schemas,
        Goal goal,
        PlannerOptions options,
        Estimate estimate,
        long startTimestamp,
        CancellationToken cancellationToken,
        Tuning? tuning = null)
    {
        var tuned = tuning ?? Tuning.Default;
        var bounds = new Planner.SearchBounds(options, startTimestamp, cancellationToken);

        PlanningDiagnostics BeforeSearch(int groundSteps) =>
            Planner.BeforeSearch(initialState, goal, options, startTimestamp, groundSteps);

        Result<PlanningSuccess, PlanningFailure> Fail(PlanningFailureKind kind, int groundSteps) =>
            Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.Of(kind, BeforeSearch(groundSteps)));

        if (Refuse(schemas, options) is { } refusal)
        {
            return Result.Failure<PlanningSuccess, PlanningFailure>(
                PlanningFailure.StrategyCannotHandleModel(BeforeSearch(0), refusal));
        }

        // No binding can make such a comparison true.
        if (goal.Comparisons.Any(
            static comparison => !comparison.Variables.Any() && !comparison.Holds(static _ => null)))
        {
            return Fail(PlanningFailureKind.SearchExhausted, 0);
        }

        StepModel model;
        if (schemas.Schemas.Any(static schema => schema.Computes))
        {
            var computing = ComputingModel.Create(initialState, schemas, goal, options, bounds, estimate, tuned);
            if (!computing.IsSuccess)
            {
                return Fail(computing.Error, 0);
            }

            model = computing.Value;
        }
        else
        {
            var prepared = Problem.Prepare(initialState, schemas, goal, options, bounds, tuned.DetectAlike);
            if (!prepared.IsSuccess)
            {
                return Fail(prepared.Error.Kind, prepared.Error.GroundSteps);
            }

            model = new ListedModel(prepared.Value, estimate, bounds);
        }

        var search = new ForwardSearch(model, options, bounds);
        var outcome = search.Run(estimate);
        var elapsed = options.TimeProvider.GetElapsedTime(startTimestamp);
        if (outcome.IsSuccess)
        {
            var node = outcome.Value;
            return Result.Success<PlanningSuccess, PlanningFailure>(new PlanningSuccess(
                search.Extract(node, schemas, goal),
                search.Diagnostics(elapsed, [], search._nodes[node].Length)));
        }

        var closest = Canonical(search._closestMissing.Select(condition => goal.Conditions[condition]));
        return Result.Failure<PlanningSuccess, PlanningFailure>(PlanningFailure.Of(
            outcome.Error, search.Diagnostics(elapsed, closest, search._closestLength)));
    }

    private static IOrderedEnumerable<Fact> Canonical(IEnumerable<Fact> facts) =>
        facts.OrderBy(static fact => fact, Comparer<Fact>.Create(ConditionOrder.CompareConditions));

    // The first operator in registration order with a parameter that none of its preconditions
    // mentions, and its first such parameter. Nothing would say which constants to try for it.
    private static StrategyRefusal? Refuse(SchemaSet schemas, PlannerOptions options)
    {
        foreach (var schema in schemas.Schemas)
        {
            foreach (var parameter in schema.Parameters)
            {
                var bound = schema.Preconditions.Any(
                    need => need.Arguments.Any(term => term is Variable variable && variable == parameter));
                if (!bound)
                {
                    return new StrategyRefusal(options.Strategy, schema.Name, new UnboundParameter(parameter));
                }
            }
        }

        return null;
    }

    // Runs until a goal state is popped, and gives its node, or until something stops it.
    private Result<int, PlanningFailureKind> Run(Estimate estimate)
    {
        static Result<int, PlanningFailureKind> Stop(PlanningFailureKind kind) =>
            Result.Failure<int, PlanningFailureKind>(kind);

        var start = StateId(_model.Start);
        _closestMissing = _model.MissingConditions(_states[start]);
        if (Push(new Node(start, G: 0, H: 0, Settled: false, Length: 0, From: null)) is PlanningFailureKind rootStop)
        {
            return Stop(rootStop);
        }

        while (true)
        {
            if (_bounds.CheckCandidate() is PlanningFailureKind tripped)
            {
                return Stop(tripped);
            }

            if (!_queue.TryDequeue(out var id, out _))
            {
                return Stop(PlanningFailureKind.SearchExhausted);
            }

            var node = _nodes[id];
            if (IsBeaten(node))
            {
                continue;
            }

            if (!node.Settled)
            {
                if (_model.Estimate(_states[node.State], out var found) is PlanningFailureKind estimateStop)
                {
                    return Stop(estimateStop);
                }

                if (found is not double workedOut)
                {
                    continue; // a dead end
                }

                var raised = workedOut > node.H;
                node.Settled = true;
                node.H = estimate == Estimate.Max ? Math.Max(node.H, workedOut) : workedOut;
                _nodes[id] = node;
                if (raised)
                {
                    Enqueue(id);
                    continue;
                }
            }

            var missing = _model.MissingConditions(_states[node.State]);
            if (missing.Count == 0)
            {
                var isGoal = _model.IsGoal(_states[node.State]);
                if (!isGoal.IsSuccess)
                {
                    return Stop(isGoal.Error);
                }

                if (isGoal.Value)
                {
                    return Result.Success<int, PlanningFailureKind>(id);
                }
            }

            if (node.Length >= _options.MaxPlanLength)
            {
                _planLengthBoundPruned = true;
                continue;
            }

            if (_nodesExpanded >= _options.MaxIterations)
            {
                return Stop(PlanningFailureKind.IterationLimitReached);
            }

            if (_nodesExpanded == 0 || missing.Count < _closestMissing.Count)
            {
                _closestMissing = missing;
                _closestLength = node.Length;
            }

            _nodesExpanded++;
            if (Expand(id) is PlanningFailureKind stopped)
            {
                return Stop(stopped);
            }
        }
    }

    private PlanningFailureKind? Expand(int id)
    {
        var node = _nodes[id];
        var state = _states[node.State];
        if (_model.Open(state) is PlanningFailureKind openStop)
        {
            return openStop;
        }

        var first = _model.Alike.FirstInSituation(state);

        foreach (var step in _model.Applicable(state))
        {
            if (step.Member is int member && !first[member])
            {
                continue;
            }

            if (_bounds.CheckCandidate() is PlanningFailureKind tripped)
            {
                return tripped;
            }

            var child = new Node(
                StateId(Apply(state, step)),
                G: AddCapped(node.G, step.Cost),
                H: Math.Max(node.H - step.Cost, 0),
                Settled: false,
                Length: node.Length + 1,
                From: (id, step));
            if (HasRouteAsGoodAs(child))
            {
                continue;
            }

            if (Push(child) is PlanningFailureKind full)
            {
                return full;
            }
        }

        return null;
    }

    private int StateId(int[] state)
    {
        if (!_stateIds.TryGetValue(state, out var id))
        {
            id = _states.Count;
            _states.Add(state);
            _stateIds.Add(state, id);
            _routes.Add([]);
        }

        return id;
    }

    // Length counts only when a limit on it is set. Without one, a cheaper route is always better.
    private bool IsAsGood(Route route, double g, int length) =>
        route.G <= g && (_options.MaxPlanLength is null || route.Length <= length);

    private bool HasRouteAsGoodAs(Node node)
    {
        foreach (var route in _routes[node.State])
        {
            if (IsAsGood(route, node.G, node.Length))
            {
                return true;
            }
        }

        return false;
    }

    // A queued node's own route stays on the list until another as good replaces it.
    private bool IsBeaten(Node node) => !_routes[node.State].Contains(new Route(node.G, node.Length));

    // The push checkpoint, then the push. The caller has made sure that no known route is as good.
    private PlanningFailureKind? Push(Node node)
    {
        if (_bounds.CheckPush() is PlanningFailureKind full)
        {
            return full;
        }

        var route = new Route(node.G, node.Length);
        var routes = _routes[node.State];
        routes.RemoveAll(known => IsAsGood(route, known.G, known.Length));
        routes.Add(route);
        _nodes.Add(node);
        _bounds.NodesCreated++;
        Enqueue(_nodes.Count - 1);
        return null;
    }

    private void Enqueue(int id)
    {
        var node = _nodes[id];
        _queue.Enqueue(id, new Entry(AddCapped(node.G, node.H), node.H, id));
    }

    private PlanningDiagnostics Diagnostics(TimeSpan elapsed, IEnumerable<Fact> closestGoalSet, int closestLength) =>
        new(
            _nodesExpanded,
            _nodes.Count,
            elapsed,
            closestGoalSet,
            closestLength,
            _planLengthBoundPruned,
            _model.GroundSteps);

    // Reads the plan back through the parent links.
    private Plan Extract(int node, SchemaSet schemas, Goal goal)
    {
        var steps = new List<PlanStep>(_nodes[node].Length);
        var link = _nodes[node].From;
        while (link is (int parent, Step step))
        {
            steps.Add(Ground(step, schemas));
            link = _nodes[parent].From;
        }

        steps.Reverse();
        return new Plan(steps, goal, new Cost(_nodes[node].G));
    }

    private PlanStep Ground(Step step, SchemaSet schemas)
    {
        var schema = schemas.Schemas[step.Schema];
        var slots = _model.Operators[step.Schema].Slots;

        Constant Value(Variable variable) => _model.Constants[step.Values[slots.IndexOf(variable)]];

        Constant Constant(Term term) => term as Constant ?? Value((Variable)term);

        GroundFact Fact(Fact fact) => new(fact.Functor, [.. fact.Arguments.Select(Constant)]);

        Constant Argument(EffectArgument argument) => argument is TermArgument term
            ? Constant(term.Term)
            : (((SumArgument)argument).Sum.Evaluate(Value)
                ?? throw new InvalidOperationException("A step is made only when its sums give numbers.")).Constant;

        GroundFact Effect(Effect effect) => effect is FactEffect plain
            ? Fact(plain.Fact)
            : new(effect.Functor, [.. ((ComputedFact)effect).Arguments.Select(Argument)]);

        return new PlanStep(
            schema.Name,
            schema.Parameters.Select(Value),
            schema.Preconditions.Select(Fact),
            schema.AddList.Select(Effect),
            schema.DeleteList.Select(Fact),
            new Cost(step.Cost));
    }

    // (state − deletes) ∪ adds. All three lists are ascending, and no delete is also an add.
    private static int[] Apply(int[] state, Step step)
    {
        var next = new List<int>(state.Length + step.Adds.Length);
        var add = 0;
        foreach (var fact in state)
        {
            while (add < step.Adds.Length && step.Adds[add] < fact)
            {
                next.Add(step.Adds[add++]);
            }

            if (add < step.Adds.Length && step.Adds[add] == fact)
            {
                add++;
            }

            if (Array.BinarySearch(step.Deletes, fact) < 0)
            {
                next.Add(fact);
            }
        }

        while (add < step.Adds.Length)
        {
            next.Add(step.Adds[add++]);
        }

        return [.. next];
    }
}