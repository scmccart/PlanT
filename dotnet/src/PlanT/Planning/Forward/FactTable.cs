using System.Linq;

using PlanT.Operators;
using PlanT.Terms;

namespace PlanT.Planning.Forward;

// An argument of a pattern is a number: a constant's number when it is not negative, and otherwise
// the complement of a variable's slot.
internal sealed record Pattern(int Functor, int[] Args);

// An operator with its variables replaced by slots. The parameters come first, in order, then the
// other variables in the order in which the preconditions first use them. So comparing two steps of
// one operator by their values, slot by slot, is the design's step order.
internal sealed record Operator(
    List<Variable> Slots,
    int[] Parameters,
    Pattern[] Needs,
    Pattern[] Adds,
    Pattern[] Deletes);

// The constants and the facts met so far, numbered in the order they were met. A fact is held as
// its functor's number followed by its arguments' numbers.
internal sealed class FactTable
{
    // A slot that has no value yet. No constant has this number.
    public const int Unbound = -1;

    private readonly Dictionary<Constant, int> _constantIds = [];
    private readonly Dictionary<(string Name, int Arity), int> _functorIds = [];
    private readonly Dictionary<int[], int> _ids = new(IntArrayComparer.Instance);
    private readonly List<int[]> _facts = [];
    private readonly List<List<int>> _byFunctor = [];
    private readonly Dictionary<(int Functor, int Position, int Constant), List<int>> _byArgument = [];

    public List<Constant> Constants { get; } = [];

    // The start facts are the first ones.
    public int StartCount { get; set; }

    public int Count => _facts.Count;

    public int FunctorCount => _byFunctor.Count;

    public int Constant(Constant constant)
    {
        if (_constantIds.TryGetValue(constant, out var id))
        {
            return id;
        }

        id = Constants.Count;
        Constants.Add(constant);
        _constantIds.Add(constant, id);
        return id;
    }

    public int Functor(string name, int arity)
    {
        if (!_functorIds.TryGetValue((name, arity), out var id))
        {
            id = _byFunctor.Count;
            _functorIds.Add((name, arity), id);
            _byFunctor.Add([]);
        }

        return id;
    }

    public int Add(int[] fact)
    {
        if (_ids.TryGetValue(fact, out var id))
        {
            return id;
        }

        id = _facts.Count;
        _byFunctor[fact[0]].Add(id);
        for (var position = 1; position < fact.Length; position++)
        {
            var key = (fact[0], position, fact[position]);
            if (!_byArgument.TryGetValue(key, out var list))
            {
                list = [];
                _byArgument.Add(key, list);
            }

            list.Add(id);
        }

        _facts.Add(fact);
        _ids.Add(fact, id);
        return id;
    }

    public int[] Fact(int id) => _facts[id];

    public ReadOnlySpan<int> ArgsOf(int id) => _facts[id].AsSpan(1);

    public bool TryFind(int[] fact, out int id) => _ids.TryGetValue(fact, out id);

    public bool IsStartFact(int[] fact) => _ids.TryGetValue(fact, out var id) && id < StartCount;

    public IReadOnlyList<int> OfFunctor(int functor) => _byFunctor[functor];

    // The fewest facts that can match the pattern under these values, by one bound argument or by
    // none. The list is in ascending order.
    public List<int> Candidates(Pattern pattern, int[] values)
    {
        var best = _byFunctor[pattern.Functor];
        for (var position = 0; position < pattern.Args.Length; position++)
        {
            var constant = ValueOf(pattern.Args[position], values);
            if (constant == Unbound)
            {
                continue;
            }

            if (!_byArgument.TryGetValue((pattern.Functor, position + 1, constant), out var matching))
            {
                return [];
            }

            if (matching.Count < best.Count)
            {
                best = matching;
            }
        }

        return best;
    }

    public Pattern Pattern(Fact fact, List<Variable> slots)
    {
        var functor = Functor(fact.Functor, fact.Arguments.Length);
        var args = fact.Arguments
            .Select(term => term is Constant constant ? Constant(constant) : ~Slot((Variable)term, slots))
            .ToArray();
        return new Pattern(functor, args);
    }

    public Operator Operator(OperatorSchema schema)
    {
        var slots = new List<Variable>();
        var parameters = schema.Parameters.Select(parameter => Slot(parameter, slots)).ToArray();
        var needs = schema.Preconditions.Select(fact => Pattern(fact, slots)).ToArray();
        var adds = schema.PlainAdds.Select(fact => Pattern(fact, slots)).ToArray();
        var deletes = schema.DeleteList.Select(fact => Pattern(fact, slots)).ToArray();
        return new Operator(slots, parameters, needs, adds, deletes);
    }

    public static int Slot(Variable variable, List<Variable> slots)
    {
        var slot = slots.IndexOf(variable);
        if (slot < 0)
        {
            slot = slots.Count;
            slots.Add(variable);
        }

        return slot;
    }

    public static int ValueOf(int arg, int[] values) => arg >= 0 ? arg : values[~arg];

    public static int[] Instantiate(Pattern pattern, ReadOnlySpan<int> values)
    {
        var fact = new int[pattern.Args.Length + 1];
        fact[0] = pattern.Functor;
        for (var position = 0; position < pattern.Args.Length; position++)
        {
            var arg = pattern.Args[position];
            fact[position + 1] = arg >= 0 ? arg : values[~arg];
        }

        return fact;
    }

    // Matches the pattern's arguments against a ground fact's, giving values to slots that have
    // none and listing those slots in the trail. On a mismatch the slots given so far stay in the
    // trail for the caller to undo.
    public static bool Bind(int[] args, ReadOnlySpan<int> fact, int[] values, List<int> trail)
    {
        for (var position = 0; position < args.Length; position++)
        {
            var arg = args[position];
            var constant = fact[position];
            if (arg >= 0)
            {
                if (arg != constant)
                {
                    return false;
                }
            }
            else if (values[~arg] == Unbound)
            {
                values[~arg] = constant;
                trail.Add(~arg);
            }
            else if (values[~arg] != constant)
            {
                return false;
            }
        }

        return true;
    }

    public static void Unbind(int[] values, List<int> trail, int keep)
    {
        for (var i = trail.Count - 1; i >= keep; i--)
        {
            values[trail[i]] = Unbound;
            trail.RemoveAt(i);
        }
    }
}