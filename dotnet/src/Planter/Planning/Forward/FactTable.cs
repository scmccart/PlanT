using System.Collections.Immutable;
using System.Linq;

using Planter.Numbers;
using Planter.Operators;
using Planter.Terms;

namespace Planter.Planning.Forward;

// An argument of a pattern is a number: a constant's number when it is not negative, and otherwise
// the complement of a variable's slot.
internal sealed record Pattern(int Functor, int[] Args);

// A fact that an operator adds. Sums is null when no argument is a sum. Otherwise it holds, for
// each argument, its sum or null, and the pattern's argument at a sum stands for nothing.
internal sealed record AddPattern(Pattern Pattern, Expression?[]? Sums)
{
    // What the pattern holds where the argument is a sum. It is negative, so it names no constant.
    public const int SumArg = int.MinValue;
}

// An operator with its variables replaced by slots. The parameters come first, in order, then the
// other variables in the order in which the preconditions first use them. So comparing two steps of
// one operator by their values, slot by slot, is the design's step order.
internal sealed record Operator(
    List<Variable> Slots,
    int[] Parameters,
    Pattern[] Needs,
    ImmutableArray<Comparison> Comparisons,
    AddPattern[] Adds,
    Pattern[] Deletes)
{
    private readonly bool _tests = !Comparisons.IsEmpty || Adds.Any(static add => add.Sums is not null);

    // Whether these values, one for each slot, make a step: every comparison is true and every sum
    // gives a number.
    public bool MakesStep(int[] values, List<Constant> constants)
    {
        if (!_tests)
        {
            return true;
        }

        var valueOf = FactTable.Lookup(Slots, values, constants);
        foreach (var comparison in Comparisons)
        {
            if (!comparison.Holds(valueOf))
            {
                return false;
            }
        }

        foreach (var add in Adds)
        {
            foreach (var sum in add.Sums ?? [])
            {
                if (sum is not null && sum.Evaluate(valueOf) is null)
                {
                    return false;
                }
            }
        }

        return true;
    }

    // The constants that the operator names outside its comparisons and sums.
    public IEnumerable<int> Named => Needs.Concat(Deletes).Concat(Adds.Select(static add => add.Pattern))
        .SelectMany(static pattern => pattern.Args)
        .Where(static arg => arg >= 0);
}

// The constants and the facts met so far, numbered in the order they were met. A fact is held as
// its functor's number followed by its arguments' numbers. A join matches only the facts that were
// published.
internal sealed class FactTable
{
    // A slot that has no value yet. No constant has this number.
    public const int Unbound = -1;

    private readonly Dictionary<Constant, int> _constantIds = [];
    private readonly Dictionary<(string Name, int Arity), int> _functorIds = [];
    private readonly List<string> _functorNames = [];
    private readonly Dictionary<int[], int> _ids = new(IntArrayComparer.Instance);
    private readonly List<int[]> _facts = [];

    // The published facts, in the order they were published.
    private readonly List<List<int>> _byFunctor = [];
    private readonly Dictionary<(int Functor, int Position, int Constant), List<int>> _byArgument = [];

    public List<Constant> Constants { get; } = [];

    // The start facts are the first ones.
    public int StartCount { get; private set; }

    public int Count => _facts.Count;

    public int FunctorCount => _byFunctor.Count;

    // The facts of the start state, none of them published.
    public static FactTable StartingWith(IEnumerable<GroundFact> initialFacts)
    {
        var table = new FactTable();
        foreach (var fact in initialFacts)
        {
            var key = new int[fact.Arguments.Length + 1];
            key[0] = table.Functor(fact.Functor, fact.Arguments.Length);
            for (var i = 0; i < fact.Arguments.Length; i++)
            {
                key[i + 1] = table.Constant((Constant)fact.Arguments[i]);
            }

            table.Add(key);
        }

        table.StartCount = table.Count;
        return table;
    }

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
            _functorNames.Add(name);
            _byFunctor.Add([]);
        }

        return id;
    }

    // The number of a fact, which is a new one when it was not met before.
    public int Add(int[] fact)
    {
        if (_ids.TryGetValue(fact, out var id))
        {
            return id;
        }

        id = _facts.Count;
        _facts.Add(fact);
        _ids.Add(fact, id);
        return id;
    }

    // Lets joins match the fact from now on. Each fact is published at most once.
    public void Publish(int id)
    {
        var fact = _facts[id];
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
    }

    // Adds the effect of a step that Operator.MakesStep allows.
    public int AddEffect(AddPattern add, Operator op, ReadOnlySpan<int> values)
    {
        var fact = Instantiate(add.Pattern, values);
        if (add.Sums is { } sums)
        {
            var valueOf = Lookup(op.Slots, values.ToArray(), Constants);
            for (var position = 0; position < sums.Length; position++)
            {
                if (sums[position] is { } sum)
                {
                    var number = sum.Evaluate(valueOf)
                        ?? throw new InvalidOperationException("A step is made only when its sums give numbers.");
                    fact[position + 1] = Constant(number.Constant);
                }
            }
        }

        return Add(fact);
    }

    // The fact as a host writes it.
    public Fact Spelled(int id)
    {
        var fact = _facts[id];
        var args = new Term[fact.Length - 1];
        for (var position = 1; position < fact.Length; position++)
        {
            args[position - 1] = Constants[fact[position]];
        }

        return new Fact(_functorNames[fact[0]], args);
    }

    public int[] Fact(int id) => _facts[id];

    public int FunctorOf(int id) => _facts[id][0];

    public ReadOnlySpan<int> ArgsOf(int id) => _facts[id].AsSpan(1);

    public bool TryFind(int[] fact, out int id) => _ids.TryGetValue(fact, out id);

    public bool IsStartFact(int[] fact) => _ids.TryGetValue(fact, out var id) && id < StartCount;

    public IReadOnlyList<int> OfFunctor(int functor) => _byFunctor[functor];

    // The fewest published facts that can match the pattern under these values, by one bound
    // argument or by none.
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
        var args = fact.Arguments.Select(term => Arg(term, slots)).ToArray();
        return new Pattern(functor, args);
    }

    public Operator Operator(OperatorSchema schema)
    {
        var slots = new List<Variable>();
        var parameters = schema.Parameters.Select(parameter => Slot(parameter, slots)).ToArray();
        var needs = schema.Preconditions.Select(fact => Pattern(fact, slots)).ToArray();
        var deletes = schema.DeleteList.Select(fact => Pattern(fact, slots)).ToArray();
        var adds = schema.AddList.Select(effect => Effect(effect, slots)).ToArray();
        return new Operator(slots, parameters, needs, schema.Comparisons, adds, deletes);
    }

    private int Arg(Term term, List<Variable> slots) =>
        term is Constant constant ? Constant(constant) : ~Slot((Variable)term, slots);

    private AddPattern Effect(Effect effect, List<Variable> slots)
    {
        if (effect is FactEffect plain)
        {
            return new AddPattern(Pattern(plain.Fact, slots), Sums: null);
        }

        var computed = (ComputedFact)effect;
        var functor = Functor(computed.Functor, computed.Arity);
        var args = new int[computed.Arity];
        var sums = new Expression?[computed.Arity];
        for (var position = 0; position < args.Length; position++)
        {
            if (computed.Arguments[position] is TermArgument term)
            {
                args[position] = Arg(term.Term, slots);
            }
            else
            {
                args[position] = AddPattern.SumArg;
                sums[position] = ((SumArgument)computed.Arguments[position]).Sum;
            }
        }

        return new AddPattern(new Pattern(functor, args), sums);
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

    // The values of variables, for comparisons and sums. A variable without a value has none.
    public static Func<Variable, Constant?> Lookup(List<Variable> slots, int[] values, List<Constant> constants) =>
        variable =>
        {
            var slot = slots.IndexOf(variable);
            return slot < 0 || values[slot] == Unbound ? null : constants[values[slot]];
        };

    public static int ValueOf(int arg, int[] values) => arg >= 0 ? arg : values[~arg];

    public static int[] Instantiate(Pattern pattern, ReadOnlySpan<int> values)
    {
        var fact = new int[pattern.Args.Length + 1];
        fact[0] = pattern.Functor;
        for (var position = 0; position < pattern.Args.Length; position++)
        {
            var arg = pattern.Args[position];
            if (arg != AddPattern.SumArg)
            {
                fact[position + 1] = arg >= 0 ? arg : values[~arg];
            }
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