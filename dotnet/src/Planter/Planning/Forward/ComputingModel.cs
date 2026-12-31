using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.States;
using Planter.Terms;

namespace Planter.Planning.Forward;

// The model of a planning call in which some operator adds a sum (design "Models That Compute").
// The facts it can reach may have no end, so nothing is listed first. Steps are made as facts become
// known, and the estimate prices facts in order and can stop early.
//
// Which facts become known is part of the contract that the implementations share, because it
// decides how many steps are made.
internal sealed class ComputingModel : StepModel
{
    // How many facts beyond the state's own an estimate prices before it stops. A constant that the
    // implementations share, because it decides node counts.
    public const int DefaultCutOff = 1_000;

    // What is kept for each fact met, known or not.
    private sealed class Entry(int[] meets, Fact spelled)
    {
        public bool Known;

        // Whether the state being looked at holds it.
        public bool Holds;

        // The goal conditions it meets, each on its own.
        public readonly int[] Meets = meets;

        // The steps that need it, ascending.
        public readonly List<int> NeededBy = [];

        // Its price or the lowest offer for one, in the estimate numbered Offered. The price is
        // settled in the estimate numbered Settled.
        public double Price;
        public long Offered;
        public long Settled;

        // For the canonical condition order, which breaks ties between offers.
        public readonly Fact Spelled = spelled;
    }

    // How many preconditions of a step have no price yet, in the estimate numbered Estimate.
    private record struct Missing(long Estimate, int Count);

    private static readonly Comparer<(double Price, Fact Spelled)> OfferOrder =
        Comparer<(double Price, Fact Spelled)>.Create(static (a, b) =>
        {
            var byPrice = a.Price.CompareTo(b.Price);
            return byPrice != 0 ? byPrice : ConditionOrder.CompareConditions(a.Spelled, b.Spelled);
        });

    private readonly SchemaSet _schemas;
    private readonly State _initialState;
    private readonly Estimate _estimate;
    private readonly int _cutOff;
    private readonly Planner.SearchBounds _bounds;
    private readonly FactTable _facts;
    private readonly GoalTest _goal;

    // The useful operators without a precondition.
    private readonly int[] _freeOperators;

    // The preconditions of useful operators that each functor's facts can match.
    private readonly List<(int Operator, int Position)>[] _users;

    // The start facts that no useful operator can add or delete, and the others.
    private readonly int[] _fixed;
    private readonly int[] _start;

    // The price of each goal condition when only the fixed facts have one.
    private readonly double?[] _goalAtFirst;

    // Whether the fixed facts are known and the steps without preconditions made.
    private bool _begun;
    private readonly List<Entry> _entries = [];

    // Every step made, as the joins found it and as the search uses it.
    private readonly FoundSteps _found;
    private readonly Join _join;
    private readonly List<Step> _steps = [];
    private readonly List<Missing> _missing = [];

    // The steps with no changeable precondition.
    private readonly List<int> _free = [];

    // The number of the last estimate.
    private long _estimates;
    private readonly PriorityQueue<int, (double Price, Fact Spelled)> _offers = new(OfferOrder);

    private ComputingModel(
        State initialState,
        SchemaSet schemas,
        FactTable facts,
        Operator[] operators,
        GoalTest goal,
        bool[] useful,
        AlikeObjects alike,
        PlannerOptions options,
        Planner.SearchBounds bounds,
        Estimate estimate,
        int cutOff)
        : base(operators, facts.Constants, alike)
    {
        _schemas = schemas;
        _initialState = initialState;
        _facts = facts;
        _goal = goal;
        _bounds = bounds;
        _estimate = estimate;
        _cutOff = cutOff;

        // A predicate is changeable when a useful operator adds or deletes it.
        var changeable = new bool[facts.FunctorCount];
        for (var id = 0; id < operators.Length; id++)
        {
            if (!useful[id])
            {
                continue;
            }

            foreach (var pattern in operators[id].Adds.Select(static add => add.Pattern).Concat(operators[id].Deletes))
            {
                changeable[pattern.Functor] = true;
            }
        }

        Changeable = changeable;
        var startFacts = Enumerable.Range(0, facts.StartCount).ToArray();
        _start = [.. startFacts.Where(fact => changeable[facts.FunctorOf(fact)])];
        _fixed = [.. startFacts.Where(fact => !changeable[facts.FunctorOf(fact)])];

        _freeOperators =
            [.. Enumerable.Range(0, operators.Length).Where(id => useful[id] && operators[id].Needs.Length == 0)];
        _users = Join.Users(facts, operators, id => useful[id]);
        _found = new FoundSteps(operators);
        _join = new Join(facts, operators, _found, options.MaxGroundSteps, bounds);

        EnterNewFacts();
        _goalAtFirst = new double?[goal.Patterns.Length];
        foreach (var fact in _fixed)
        {
            Meet(fact, 0, _goalAtFirst);
        }
    }

    // Whether a useful operator adds or deletes facts of each functor.
    private bool[] Changeable { get; }

    public override int[] Start => _start;

    public override int GroundSteps => _found.Count;

    public static Result<ComputingModel, PlanningFailureKind> Create(
        State initialState,
        SchemaSet schemas,
        Goal goal,
        PlannerOptions options,
        Planner.SearchBounds bounds,
        Estimate estimate,
        Tuning tuning)
    {
        var numeric = ComparesOrComputes(schemas, goal);
        var facts = FactTable.StartingWith(initialState.Facts);
        var operators = schemas.Schemas.Select(facts.Operator).ToArray();
        var goalTest = new GoalTest(facts, goal);
        var useful = Useful(operators, goalTest, facts.FunctorCount);

        // A cost function is given constants that are not known yet, so it rules out every group.
        var pricesAnObject = Enumerable.Range(0, operators.Length).Any(id =>
            useful[id] && schemas.Schemas[id].Cost is ComputedCost && !schemas.Schemas[id].Parameters.IsEmpty);
        var alike = AlikeObjects.None();
        if (tuning.DetectAlike && !pricesAnObject)
        {
            var detected = AlikeObjects.Detect(facts, operators, goalTest.Patterns, [], numeric, bounds);
            if (!detected.IsSuccess)
            {
                return Result.Failure<ComputingModel, PlanningFailureKind>(detected.Error);
            }

            alike = detected.Value;
        }

        return Result.Success<ComputingModel, PlanningFailureKind>(new ComputingModel(
            initialState, schemas, facts, operators, goalTest, useful, alike, options, bounds, estimate,
            tuning.CutOff));
    }

    // The operators that add a predicate which the goal or a useful operator reads.
    private static bool[] Useful(Operator[] operators, GoalTest goal, int functorCount)
    {
        var wanted = new bool[functorCount];
        foreach (var pattern in goal.Patterns)
        {
            wanted[pattern.Functor] = true;
        }

        var useful = new bool[operators.Length];
        var changed = true;
        while (changed)
        {
            changed = false;
            for (var id = 0; id < operators.Length; id++)
            {
                if (useful[id] || !operators[id].Adds.Any(add => wanted[add.Pattern.Functor]))
                {
                    continue;
                }

                useful[id] = true;
                changed = true;
                foreach (var need in operators[id].Needs)
                {
                    wanted[need.Functor] = true;
                }
            }
        }

        return useful;
    }

    // Makes an entry for each fact that has none yet.
    private void EnterNewFacts()
    {
        for (var fact = _entries.Count; fact < _facts.Count; fact++)
        {
            Alike.List(_facts.FunctorOf(fact), _facts.ArgsOf(fact));
            var meets = new List<int>();
            for (var condition = 0; condition < _goal.Patterns.Length; condition++)
            {
                if (_goal.IsMetBy(condition, fact, _facts))
                {
                    meets.Add(condition);
                }
            }

            _entries.Add(new Entry([.. meets], _facts.Spelled(fact)));
        }
    }

    // Makes the fact known, and every step whose preconditions are all known with it.
    private PlanningFailureKind? Learn(int fact)
    {
        var entry = _entries[fact];
        if (entry.Known)
        {
            return null;
        }

        entry.Known = true;
        _facts.Publish(fact);
        foreach (var (id, position) in _users[_facts.FunctorOf(fact)])
        {
            if (_join.Run(id, fact, position) is PlanningFailureKind stop)
            {
                return stop;
            }
        }

        return MakeSteps();
    }

    // Completes the steps that joins have found since the last call.
    private PlanningFailureKind? MakeSteps()
    {
        for (var id = _steps.Count; id < _found.Count; id++)
        {
            var schema = _found.OperatorOf(id);
            var op = Operators[schema];
            var values = _found.Values(id).ToArray();
            if (Price(_schemas.Schemas[schema], op, values, Constants, _initialState, _bounds, out var cost)
                is PlanningFailureKind stop)
            {
                return stop;
            }

            var needs = new List<int>();
            foreach (var fact in _found.Needs(id))
            {
                if (Changeable[_facts.FunctorOf(fact)] && !needs.Contains(fact))
                {
                    needs.Add(fact);
                }
            }

            var adds = new SortedSet<int>();
            foreach (var add in op.Adds)
            {
                adds.Add(_facts.AddEffect(add, op, values));
            }

            // Also one that no step has added yet: a later one may.
            var deletes = new SortedSet<int>();
            foreach (var delete in op.Deletes)
            {
                deletes.Add(_facts.Add(FactTable.Instantiate(delete, values)));
            }

            deletes.ExceptWith(adds);

            var step = new Step
            {
                Schema = schema,
                Values = values,
                Cost = cost,
                Needs = [.. needs],
                Adds = [.. adds],
                Deletes = [.. deletes],
                Member = Alike.MemberOf(values),
            };
            EnterNewFacts();
            foreach (var fact in step.Needs)
            {
                _entries[fact].NeededBy.Add(id);
            }

            if (step.Needs.Length == 0)
            {
                _free.Add(id);
            }

            _steps.Add(step);
            _missing.Add(default);
        }

        return null;
    }

    private void Settle(int fact, double price)
    {
        var entry = _entries[fact];
        entry.Price = price;
        entry.Settled = _estimates;
    }

    private bool IsSettled(int fact) => _entries[fact].Settled == _estimates;

    // Offers the effects of a step whose preconditions all have their prices.
    private void Apply(int id)
    {
        var step = _steps[id];
        var needs = 0.0;
        foreach (var fact in step.Needs)
        {
            needs = Estimator.Together(_estimate, needs, _entries[fact].Price);
        }

        var price = ForwardSearch.AddCapped(needs, step.Cost);
        foreach (var fact in step.Adds)
        {
            var entry = _entries[fact];
            var isBetter = entry.Offered != _estimates || price < entry.Price;
            if (entry.Settled != _estimates && isBetter)
            {
                entry.Price = price;
                entry.Offered = _estimates;
                _offers.Enqueue(fact, (price, entry.Spelled));
            }
        }
    }

    // Applies each step made before end for which this fact was the last without a price.
    private void CountDown(int fact, int end)
    {
        foreach (var id in _entries[fact].NeededBy)
        {
            if (id >= end)
            {
                break; // the list is ascending
            }

            var missing = _missing[id];
            if (missing.Estimate != _estimates)
            {
                missing = new Missing(_estimates, _steps[id].Needs.Length);
            }

            missing.Count--;
            _missing[id] = missing;
            if (missing.Count == 0)
            {
                Apply(id);
            }
        }
    }

    // The unpriced fact with the lowest offer.
    private bool TryNextOffer(out int fact, out double price)
    {
        while (_offers.TryDequeue(out fact, out var offer))
        {
            if (!IsSettled(fact))
            {
                price = offer.Price;
                return true;
            }
        }

        price = 0;
        return false;
    }

    private void Meet(int fact, double price, double?[] goal)
    {
        foreach (var condition in _entries[fact].Meets)
        {
            goal[condition] ??= price;
        }
    }

    // The price of the goal, where a condition without a price has the price given.
    private double Goal(double?[] goal, double unpriced)
    {
        var total = 0.0;
        foreach (var price in goal)
        {
            total = Estimator.Together(_estimate, total, price ?? unpriced);
        }

        return total;
    }

    private static bool AllPriced(double?[] goal) => Array.TrueForAll(goal, static price => price is not null);

    public override PlanningFailureKind? Estimate(int[] state, out double? estimate)
    {
        estimate = null;
        _estimates++;
        _offers.Clear();
        var goal = (double?[])_goalAtFirst.Clone();
        foreach (var fact in state)
        {
            Settle(fact, 0);
            Meet(fact, 0, goal);
        }

        if (AllPriced(goal))
        {
            estimate = 0;
            return null;
        }

        if (Open(state) is PlanningFailureKind openStop)
        {
            return openStop;
        }

        foreach (var id in _free)
        {
            Apply(id);
        }

        foreach (var fact in state)
        {
            CountDown(fact, _steps.Count);
        }

        var priced = 0;
        while (true)
        {
            if (!TryNextOffer(out var fact, out var price))
            {
                return null; // the goal cannot be reached
            }

            if (priced == _cutOff)
            {
                // Prices never fall, so no price found is above this one.
                estimate = _estimate == Forward.Estimate.Max ? price : Goal(goal, price);
                return null;
            }

            priced++;
            Settle(fact, price);
            Meet(fact, price, goal);
            if (AllPriced(goal))
            {
                estimate = Goal(goal, price);
                return null;
            }

            var madeBefore = _steps.Count;
            if (Learn(fact) is PlanningFailureKind stop)
            {
                return stop;
            }

            CountDown(fact, madeBefore);

            // A new step's other preconditions were known, but may have no price in this estimate.
            for (var id = madeBefore; id < _steps.Count; id++)
            {
                var count = 0;
                foreach (var need in _steps[id].Needs)
                {
                    count += IsSettled(need) ? 0 : 1;
                }

                _missing[id] = new Missing(_estimates, count);
                if (count == 0)
                {
                    Apply(id);
                }
            }
        }
    }

    public override PlanningFailureKind? Open(int[] state)
    {
        if (!_begun)
        {
            _begun = true;
            foreach (var id in _freeOperators)
            {
                if (_join.RunWithoutNeeds(id) is PlanningFailureKind stop)
                {
                    return stop;
                }
            }

            if (MakeSteps() is PlanningFailureKind made)
            {
                return made;
            }

            foreach (var fact in _fixed)
            {
                if (Learn(fact) is PlanningFailureKind stop)
                {
                    return stop;
                }
            }
        }

        foreach (var fact in state)
        {
            if (Learn(fact) is PlanningFailureKind stop)
            {
                return stop;
            }
        }

        return null;
    }

    public override List<Step> Applicable(int[] state)
    {
        foreach (var fact in state)
        {
            _entries[fact].Holds = true;
        }

        var applicable = new List<Step>(_free.Count);
        foreach (var id in _free)
        {
            applicable.Add(_steps[id]);
        }

        foreach (var fact in state)
        {
            foreach (var id in _entries[fact].NeededBy)
            {
                // Each step is looked at once, at its first precondition.
                var step = _steps[id];
                if (step.Needs[0] == fact && Array.TrueForAll(step.Needs, need => _entries[need].Holds))
                {
                    applicable.Add(step);
                }
            }
        }

        foreach (var fact in state)
        {
            _entries[fact].Holds = false;
        }

        applicable.Sort(CompareSteps);
        return applicable;
    }

    // Step order: operators in registration order, then the values, slot by slot.
    private int CompareSteps(Step a, Step b)
    {
        var order = a.Schema.CompareTo(b.Schema);
        for (var slot = 0; order == 0 && slot < a.Values.Length; slot++)
        {
            order = ConditionOrder.CompareConstants(Constants[a.Values[slot]], Constants[b.Values[slot]]);
        }

        return order;
    }

    public override List<int> MissingConditions(int[] state)
    {
        var met = (double?[])_goalAtFirst.Clone();
        foreach (var fact in state)
        {
            Meet(fact, 0, met);
        }

        var missing = new List<int>();
        for (var condition = 0; condition < met.Length; condition++)
        {
            if (met[condition] is null)
            {
                missing.Add(condition);
            }
        }

        return missing;
    }

    public override Result<bool, PlanningFailureKind> IsGoal(int[] state)
    {
        var conditions = new Condition[_goal.Patterns.Length];
        for (var condition = 0; condition < conditions.Length; condition++)
        {
            var matches = new List<ConditionMatch>();
            foreach (var fact in _fixed.Concat(state))
            {
                if (_entries[fact].Meets.Contains(condition))
                {
                    matches.Add(new ConditionMatch(null, _facts.Fact(fact)));
                }
            }

            conditions[condition] = new Condition([.. matches]);
        }

        return _goal.IsSatisfied(Constants, conditions, [], _bounds);
    }
}