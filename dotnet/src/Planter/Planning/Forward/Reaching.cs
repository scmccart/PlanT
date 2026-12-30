using System.Runtime.InteropServices;

namespace Planter.Planning.Forward;

// The ground steps found by joins, before any is dropped. The lists lie end to end: step i has its
// values from ValuesAt[i], one for each slot of its operator, and so on.
internal sealed class FoundSteps(Operator[] operators)
{
    private readonly List<int> _operator = [];
    private readonly List<int> _valuesAt = [];
    private readonly List<int> _values = [];
    private readonly List<int> _needsAt = [];
    private readonly List<int> _needs = [];

    // Filled by AddEffects.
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
            var op = operators[_operator[step]];
            foreach (var add in op.Adds)
            {
                _adds.Add(facts.AddEffect(add, op, Values(step)));
            }
        }
    }
}

// Finds steps by matching one operator's preconditions against the published facts, and tests each
// match's comparisons and sums before it is counted.
//
// A join finds the matches of one operator whose newest fact is _newest, the fact published last,
// matched by the precondition at _position. Every other precondition is matched by a fact published
// earlier, or by _newest itself when it comes after _position. So a match is found once, at the
// first precondition that its newest fact matches, and no step is found twice.
internal sealed class Join(
    FactTable facts, Operator[] operators, FoundSteps found, int? limit, Planner.SearchBounds bounds)
{
    private readonly List<int> _trail = [];
    private readonly Stack<Frame> _frames = [];
    private Operator _operator = null!;
    private int _operatorId;
    private int _newest;
    private int _position;
    private int[] _values = [];
    private int[] _matched = [];

    // The preconditions that each functor's facts can match, of the operators that isKept accepts.
    public static List<(int Operator, int Position)>[] Users(
        FactTable facts, Operator[] operators, Func<int, bool> isKept)
    {
        var users = new List<(int Operator, int Position)>[facts.FunctorCount];
        for (var i = 0; i < users.Length; i++)
        {
            users[i] = [];
        }

        for (var id = 0; id < operators.Length; id++)
        {
            if (!isKept(id))
            {
                continue;
            }

            for (var position = 0; position < operators[id].Needs.Length; position++)
            {
                users[operators[id].Needs[position].Functor].Add((id, position));
            }
        }

        return users;
    }

    // Finds the steps in which the precondition at position is the first that newest matches.
    public PlanningFailureKind? Run(int operatorId, int newest, int position)
    {
        var op = operators[operatorId];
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

        if (bounds.CheckCandidate() is PlanningFailureKind stop)
        {
            return stop;
        }

        if (FactTable.Bind(op.Needs[position].Args, facts.ArgsOf(newest), _values, _trail))
        {
            _matched[position] = newest;
            return Extend();
        }

        return null;
    }

    // Finds the one step of an operator with no precondition. It has no variable either, since the
    // strategy refuses a parameter that no precondition binds.
    public PlanningFailureKind? RunWithoutNeeds(int operatorId)
    {
        if (bounds.CheckCandidate() is PlanningFailureKind stop)
        {
            return stop;
        }

        _operator = operators[operatorId];
        _operatorId = operatorId;
        _values = [];
        _matched = [];
        return Keep();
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

            // The newest fact is the last of them.
            var fact = frame.Candidates[frame.Next];
            if (fact == _newest && frame.Need < _position)
            {
                continue;
            }

            _frames.Push(frame with { Next = frame.Next + 1 });
            if (bounds.CheckCandidate() is PlanningFailureKind stop)
            {
                return stop;
            }

            if (FactTable.Bind(_operator.Needs[frame.Need].Args, facts.ArgsOf(fact), _values, _trail))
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

            var these = facts.Candidates(_operator.Needs[need], _values);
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
        if (!_operator.MakesStep(_values, facts.Constants))
        {
            return null;
        }

        if (limit is int most && found.Count >= most)
        {
            return PlanningFailureKind.GroundStepLimitReached;
        }

        found.Keep(_operatorId, _values, _matched);
        return null;
    }
}

// Steps 1 and 2 of setup: every ground step that applies when deletes are ignored.
internal static class Reaching
{
    public static PlanningFailureKind? Run(
        FactTable facts, Operator[] operators, FoundSteps found, int? limit, Planner.SearchBounds bounds)
    {
        var join = new Join(facts, operators, found, limit, bounds);
        var users = Join.Users(facts, operators, static _ => true);
        for (var id = 0; id < operators.Length; id++)
        {
            if (operators[id].Needs.Length == 0 && join.RunWithoutNeeds(id) is PlanningFailureKind stop)
            {
                return stop;
            }
        }

        found.AddEffects(facts);

        for (var newest = 0; newest < facts.Count; newest++)
        {
            facts.Publish(newest);
            foreach (var (id, position) in users[facts.FunctorOf(newest)])
            {
                if (join.Run(id, newest, position) is PlanningFailureKind stop)
                {
                    return stop;
                }
            }

            found.AddEffects(facts);
        }

        return null;
    }
}