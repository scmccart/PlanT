using System.Linq;
using System.Threading;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Plans;
using PlanT.States;
using PlanT.Terms;
using PlanT.Unification;

namespace PlanT.Planning.Forward;

// Forward progression, the search behind the forward and forwardFast strategies, as "Forward
// Progression" in docs/designs/planner.md specifies it. Problem lists the ground steps, Estimator
// prices what is still to be done, AlikeObjects finds the interchangeable objects, and this class
// runs A* over the states. Every order in which something is tried is part of the contract that the
// implementations share, because it decides node counts.
internal sealed class ForwardSearch
{
    private readonly Problem _problem;
    private readonly PlannerOptions _options;
    private readonly Planner.SearchBounds _bounds;
    private readonly List<Node> _nodes = [];
    private readonly PriorityQueue<int, Entry> _queue = new(Comparer<Entry>.Create(Entry.Compare));

    // The changeable facts of each state met, ascending.
    private readonly List<int[]> _states = [];
    private readonly Dictionary<int[], int> _stateIds = new(IntArrayComparer.Instance);

    // The routes to each state that no other known route is as good as.
    private readonly List<List<Route>> _routes = [];

    // The facts of the state being looked at.
    private readonly bool[] _holds;

    private int _nodesExpanded;
    private bool _planLengthBoundPruned;

    // The expanded state with the fewest goal conditions that no fact matches, or the start state.
    private List<int> _closestMissing = [];
    private int _closestLength;

    private ForwardSearch(Problem problem, PlannerOptions options, Planner.SearchBounds bounds)
    {
        _problem = problem;
        _options = options;
        _bounds = bounds;
        _holds = new bool[problem.FactCount];
    }

    // A queued node. A link belongs to the node: a later route to the parent's state does not
    // change it. Settled says whether H has been worked out for this state, rather than carried over
    // from the parent.
    private record struct Node(int State, double G, double H, bool Settled, int Length, (int Parent, int Step)? From);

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

    // Plans with forward progression, for a goal that does not already hold. detectAlike is false
    // only in tests.
    public static Result<PlanningSuccess, PlanningFailure> Plan(
        State initialState,
        SchemaSet schemas,
        Goal goal,
        PlannerOptions options,
        Estimate estimate,
        long startTimestamp,
        CancellationToken cancellationToken,
        bool detectAlike = true)
    {
        var bounds = new Planner.SearchBounds(options, startTimestamp, cancellationToken);

        // What a failure before the first expansion reports: the start state is the closest one.
        PlanningDiagnostics BeforeSearch(int groundSteps) => new(
            nodesExpanded: 0,
            nodesCreated: 0,
            elapsed: options.TimeProvider.GetElapsedTime(startTimestamp),
            closestGoalSet: Canonical(goal.Conditions.Where(
                condition => !initialState.MatchUnordered(condition, Substitution.Empty).Any())),
            closestPartialPlanLength: 0,
            planLengthBoundPruned: false,
            groundSteps: groundSteps);

        if (Refuse(schemas, options) is StrategyRefusal refusal)
        {
            return Result.Failure<PlanningSuccess, PlanningFailure>(
                PlanningFailure.StrategyCannotHandleModel(BeforeSearch(0), refusal));
        }

        var prepared = Problem.Prepare(initialState, schemas, goal, options, bounds, detectAlike);
        if (!prepared.IsSuccess)
        {
            return Result.Failure<PlanningSuccess, PlanningFailure>(
                PlanningFailure.Of(prepared.Error.Kind, BeforeSearch(prepared.Error.GroundSteps)));
        }

        var search = new ForwardSearch(prepared.Value, options, bounds);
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

        var estimator = new Estimator(_problem, estimate);
        var start = StateId(_problem.Start);
        _closestMissing = MissingConditions(start);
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
                if (estimator.Of(_states[node.State]) is not double workedOut)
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

            var missing = MissingConditions(node.State);
            if (missing.Count == 0)
            {
                var isGoal = IsGoal(node.State);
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
        var first = _problem.Alike.FirstInSituation(state);

        foreach (var position in Applicable(state))
        {
            var step = _problem.Steps[position];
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
                From: (id, position));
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

    // The steps whose preconditions all hold in the state, in step order.
    private List<int> Applicable(int[] state)
    {
        Mark(state, true);
        var applicable = new List<int>();
        for (var position = 0; position < _problem.Steps.Length; position++)
        {
            var applies = true;
            foreach (var fact in _problem.Steps[position].Needs)
            {
                if (!_holds[fact])
                {
                    applies = false;
                    break;
                }
            }

            if (applies)
            {
                applicable.Add(position);
            }
        }

        Mark(state, false);
        return applicable;
    }

    private void Mark(int[] state, bool value)
    {
        foreach (var fact in state)
        {
            _holds[fact] = value;
        }
    }

    // The positions of the goal conditions that no fact of the state matches, each on its own.
    private List<int> MissingConditions(int state)
    {
        var matched = new bool[_problem.Conditions.Length];
        for (var condition = 0; condition < matched.Length; condition++)
        {
            matched[condition] = _problem.Conditions[condition].Always;
        }

        foreach (var fact in _states[state])
        {
            foreach (var condition in _problem.ConditionsOf[fact])
            {
                matched[condition] = true;
            }
        }

        var missing = new List<int>();
        for (var condition = 0; condition < matched.Length; condition++)
        {
            if (!matched[condition])
            {
                missing.Add(condition);
            }
        }

        return missing;
    }

    private Result<bool, PlanningFailureKind> IsGoal(int state)
    {
        var facts = _states[state];
        Mark(facts, true);
        var satisfied = _problem.IsSatisfied(_holds, _bounds);
        Mark(facts, false);
        return satisfied;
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
            _problem.GroundSteps);

    // Reads the plan back through the parent links.
    private Plan Extract(int node, SchemaSet schemas, Goal goal)
    {
        var steps = new List<PlanStep>(_nodes[node].Length);
        var link = _nodes[node].From;
        while (link is (int parent, int position))
        {
            steps.Add(Ground(_problem.Steps[position], schemas));
            link = _nodes[parent].From;
        }

        steps.Reverse();
        return new Plan(steps, goal, new Cost(_nodes[node].G));
    }

    private PlanStep Ground(Step step, SchemaSet schemas)
    {
        var schema = schemas.Schemas[step.Schema];
        var slots = _problem.Operators[step.Schema].Slots;

        Constant Value(Variable variable) => _problem.Constants[step.Values[slots.IndexOf(variable)]];

        GroundFact Fact(Fact fact) => new(
            fact.Functor,
            [.. fact.Arguments.Select(term => term as Constant ?? Value((Variable)term))]);

        return new PlanStep(
            schema.Name,
            schema.Parameters.Select(Value),
            schema.Preconditions.Select(Fact),
            schema.AddList.Select(Fact),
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