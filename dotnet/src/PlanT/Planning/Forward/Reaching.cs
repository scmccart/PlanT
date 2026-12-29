using System.Runtime.InteropServices;

namespace PlanT.Planning.Forward;

// The ground steps found by reaching, before any is dropped. The lists lie end to end: step i has
// its values from ValuesAt[i], one for each slot of its operator, and so on.
internal sealed class FoundSteps(Operator[] operators)
{
    private readonly List<int> _operator = [];
    private readonly List<int> _valuesAt = [];
    private readonly List<int> _values = [];
    private readonly List<int> _needsAt = [];
    private readonly List<int> _needs = [];
    private readonly List<int> _addsAt = [];
    private readonly List<int> _adds = [];

    public int Count => _operator.Count;

    public int OperatorOf(int step) => _operator[step];

    public ReadOnlySpan<int> Values(int step) =>
        CollectionsMarshal.AsSpan(_values).Slice(_valuesAt[step], operators[_operator[step]].Slots.Count);

    public ReadOnlySpan<int> Needs(int step) =>
        CollectionsMarshal.AsSpan(_needs).Slice(_needsAt[step], operators[_operator[step]].Needs.Length);

    public ReadOnlySpan<int> Adds(int step) =>
        CollectionsMarshal.AsSpan(_adds).Slice(_addsAt[step], operators[_operator[step]].Adds.Length);

    public void Keep(int operatorId, int[] values, int[] needs)
    {
        _operator.Add(operatorId);
        _valuesAt.Add(_values.Count);
        _values.AddRange(values);
        _needsAt.Add(_needs.Count);
        _needs.AddRange(needs);
    }

    // Adds the effects of the steps found since the last call to the facts reached.
    public void AddEffects(FactTable facts)
    {
        for (var step = _addsAt.Count; step < Count; step++)
        {
            _addsAt.Add(_adds.Count);
            foreach (var add in operators[_operator[step]].Adds)
            {
                _adds.Add(facts.Add(FactTable.Instantiate(add, Values(step))));
            }
        }
    }
}

// Steps 1 and 2 of setup: every ground step that applies when deletes are ignored.
//
// A join finds the matches of one operator whose newest fact is _newest, matched by the
// precondition at _position. Every other precondition is matched by an older fact, or by _newest
// itself when it comes after _position. So a match is found once, at the first precondition that
// its newest fact matches, and no step is found twice.
internal sealed class Reaching
{
    private readonly FactTable _facts;
    private readonly FoundSteps _found;
    private readonly int? _limit;
    private readonly Planner.SearchBounds _bounds;
    private readonly List<int> _trail = [];
    private readonly Stack<Frame> _frames = [];
    private Operator _operator = null!;
    private int _operatorId;
    private int _newest;
    private int _position;
    private int[] _values = [];
    private int[] _matched = [];

    private Reaching(FactTable facts, FoundSteps found, int? limit, Planner.SearchBounds bounds)
    {
        _facts = facts;
        _found = found;
        _limit = limit;
        _bounds = bounds;
    }

    public static PlanningFailureKind? Run(
        FactTable facts, Operator[] operators, FoundSteps found, int? limit, Planner.SearchBounds bounds)
    {
        var reaching = new Reaching(facts, found, limit, bounds);

        // The preconditions that each functor's facts can match.
        var users = new List<(int Operator, int Position)>[facts.FunctorCount];
        for (var i = 0; i < users.Length; i++)
        {
            users[i] = [];
        }

        for (var id = 0; id < operators.Length; id++)
        {
            for (var position = 0; position < operators[id].Needs.Length; position++)
            {
                users[operators[id].Needs[position].Functor].Add((id, position));
            }
        }

        // An operator with no precondition has no variable either, since the strategy refuses a
        // parameter that no precondition binds. It is one step, which always applies.
        for (var id = 0; id < operators.Length; id++)
        {
            if (operators[id].Needs.Length == 0)
            {
                if (bounds.CheckCandidate() is PlanningFailureKind stop)
                {
                    return stop;
                }

                reaching._operatorId = id;
                reaching._values = [];
                reaching._matched = [];
                if (reaching.Keep() is PlanningFailureKind full)
                {
                    return full;
                }
            }
        }

        found.AddEffects(facts);

        for (var newest = 0; newest < facts.Count; newest++)
        {
            foreach (var (id, position) in users[facts.Fact(newest)[0]])
            {
                if (reaching.Join(operators[id], id, newest, position) is PlanningFailureKind stop)
                {
                    return stop;
                }
            }

            found.AddEffects(facts);
        }

        return null;
    }

    private PlanningFailureKind? Join(Operator op, int operatorId, int newest, int position)
    {
        _operator = op;
        _operatorId = operatorId;
        _newest = newest;
        _position = position;
        _values = new int[op.Slots.Count];
        Array.Fill(_values, FactTable.Unbound);
        _matched = new int[op.Needs.Length];
        Array.Fill(_matched, FactTable.Unbound);
        _trail.Clear();
        _frames.Clear();

        if (_bounds.CheckCandidate() is PlanningFailureKind stop)
        {
            return stop;
        }

        if (FactTable.Bind(op.Needs[position].Args, _facts.ArgsOf(newest), _values, _trail))
        {
            _matched[position] = newest;
            return Extend();
        }

        return null;
    }

    // One precondition of a join in progress: the facts to try for it, the next of them, and the
    // length of the trail before any was tried.
    private readonly record struct Frame(int Need, List<int> Candidates, int Next, int Depth);

    // Depth-first over the preconditions still to match, on an explicit stack, so an operator may
    // have any number of them.
    private PlanningFailureKind? Extend()
    {
        if (Descend() is PlanningFailureKind full)
        {
            return full;
        }

        while (_frames.TryPop(out var frame))
        {
            _matched[frame.Need] = FactTable.Unbound;
            FactTable.Unbind(_values, _trail, frame.Depth);
            if (frame.Next == frame.Candidates.Count)
            {
                continue;
            }

            // Ascending, so the rest are too new as well.
            var fact = frame.Candidates[frame.Next];
            if (fact > _newest || (fact == _newest && frame.Need < _position))
            {
                continue;
            }

            _frames.Push(frame with { Next = frame.Next + 1 });
            if (_bounds.CheckCandidate() is PlanningFailureKind stop)
            {
                return stop;
            }

            if (FactTable.Bind(_operator.Needs[frame.Need].Args, _facts.ArgsOf(fact), _values, _trail))
            {
                _matched[frame.Need] = fact;
                if (Descend() is PlanningFailureKind deeper)
                {
                    return deeper;
                }
            }
        }

        return null;
    }

    // Goes on to the precondition with the fewest facts to try, or keeps the match when none is
    // left. The order changes how much work the join does and never what it finds.
    private PlanningFailureKind? Descend()
    {
        var next = -1;
        List<int>? candidates = null;
        for (var need = 0; need < _operator.Needs.Length; need++)
        {
            if (_matched[need] != FactTable.Unbound)
            {
                continue;
            }

            var these = _facts.Candidates(_operator.Needs[need], _values);
            if (candidates is null || these.Count < candidates.Count)
            {
                next = need;
                candidates = these;
            }
        }

        if (candidates is null)
        {
            return Keep();
        }

        _frames.Push(new Frame(next, candidates, Next: 0, _trail.Count));
        return null;
    }

    private PlanningFailureKind? Keep()
    {
        if (_limit is int limit && _found.Count >= limit)
        {
            return PlanningFailureKind.GroundStepLimitReached;
        }

        _found.Keep(_operatorId, _values, _matched);
        return null;
    }
}