using System.Collections.Immutable;
using System.Linq;

using Planter.Numbers;
using Planter.Terms;
using Planter.Unification;

namespace Planter.Operators;

/// <summary>
/// One lifted STRIPS action definition: a name, its parameters, and the preconditions and
/// add/delete lists over those parameters (and any other variables), plus the cost of applying
/// it. Construction validates only local *shape* — a non-empty name and non-null lists; the
/// cross-schema *semantic* checks (every effect variable reachable, no duplicate signature, every
/// parameter used) are <see cref="SchemaSet"/>'s concern, not this type's.
/// </summary>
public sealed record OperatorSchema
{
    /// <summary>The schema's name. Combined with arity (parameter count), identifies its registration signature.</summary>
    public string Name { get; }

    /// <summary>The operator's formal parameters, in declaration order.</summary>
    public ImmutableArray<Variable> Parameters { get; }

    /// <summary>The conditions that must hold for this operator to apply, over <see cref="Parameters"/> and any other variables.</summary>
    public ImmutableArray<Fact> Preconditions { get; }

    /// <summary>
    /// The comparisons that must be true for this operator to apply, beside
    /// <see cref="Preconditions"/>. Set with <see cref="WithComparisons"/>.
    /// </summary>
    public ImmutableArray<Comparison> Comparisons { get; }

    /// <summary>
    /// The facts this operator asserts true when applied, some of them perhaps with a number that is
    /// computed when the step is made.
    /// </summary>
    public ImmutableArray<Effect> AddList
    {
        get
        {
            if (_addList.IsDefault)
            {
                ImmutableInterlocked.InterlockedInitialize(ref _addList, [.. PlainAdds.Select(Effect.Of)]);
            }

            return _addList;
        }
    }

    // Unset until it is first read in a copy from StandardizeApart that holds no numbers: backward
    // search makes one for every operator it tries, and reads only PlainAdds.
    private ImmutableArray<Effect> _addList;

    // The effects of AddList without a sum, as the facts that backward regression unifies. It refuses
    // a model with a sum, so there these are all of them.
    internal ImmutableArray<Fact> PlainAdds { get; }

    // Whether an effect holds a sum. An unset AddList is all plain.
    internal bool Computes => !_addList.IsDefault && PlainAdds.Length < _addList.Length;

    /// <summary>The facts this operator asserts false when applied.</summary>
    public ImmutableArray<Fact> DeleteList { get; }

    /// <summary>The cost of applying this operator; defaults to <see cref="StaticCost"/> of 1 when unspecified.</summary>
    public ActionCost Cost { get; }

    /// <summary>Constructs a schema, validating only local shape — see the type remarks for what is and isn't checked here.</summary>
    /// <param name="name">The schema's name; must not be empty or whitespace.</param>
    /// <param name="parameters">The operator's formal parameters, in declaration order.</param>
    /// <param name="preconditions">The conditions that must hold for this operator to apply.</param>
    /// <param name="addList">The facts this operator asserts true when applied.</param>
    /// <param name="deleteList">The facts this operator asserts false when applied.</param>
    /// <param name="cost">The cost of applying this operator; <see langword="null"/> defaults to a <see cref="StaticCost"/> of 1.</param>
    /// <exception cref="ArgumentException"><paramref name="name"/> is empty or whitespace.</exception>
    public OperatorSchema(
        string name,
        IEnumerable<Variable> parameters,
        IEnumerable<Fact> preconditions,
        IEnumerable<Fact> addList,
        IEnumerable<Fact> deleteList,
        ActionCost? cost = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException(
                $"Operator schema name must not be empty or whitespace; got '{name}'.", nameof(name));
        }

        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(preconditions);
        ArgumentNullException.ThrowIfNull(addList);
        ArgumentNullException.ThrowIfNull(deleteList);

        Name = name;
        Parameters = parameters.ToImmutableArray();
        Preconditions = preconditions.ToImmutableArray();
        Comparisons = [];
        PlainAdds = addList.ToImmutableArray();
        _addList = [.. PlainAdds.Select(Effect.Of)];
        DeleteList = deleteList.ToImmutableArray();
        Cost = cost ?? new StaticCost(new Cost(1));
    }

    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise (see
    // Fact.Equals), so every list member is compared by SequenceEqual here instead of relying on
    // the compiler-synthesized record equality. Cost is deliberately excluded: a ComputedCost
    // wraps a Func<> delegate whose equality is reference-based and cannot be made structural, and
    // two schemas are the same schema iff their STRIPS shape (name, parameters, preconditions,
    // comparisons, add/delete lists) matches — a StaticCost/ComputedCost difference, or two
    // ComputedCosts wrapping different delegate instances, does not make them different schemas.
    /// <summary>
    /// Structural equality over the STRIPS shape (name, parameters, preconditions, comparisons,
    /// add/delete lists) only — <see cref="Cost"/> is deliberately excluded; see the field remarks
    /// above. Sums are compared as written.
    /// </summary>
    public bool Equals(OperatorSchema? other) =>
        other is not null
        && Name == other.Name
        && Parameters.SequenceEqual(other.Parameters)
        && Preconditions.SequenceEqual(other.Preconditions)
        && Comparisons.SequenceEqual(other.Comparisons)
        && AddList.SequenceEqual(other.AddList)
        && DeleteList.SequenceEqual(other.DeleteList);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Name);
        foreach (var parameter in Parameters)
        {
            hash.Add(parameter);
        }

        foreach (var fact in Preconditions)
        {
            hash.Add(fact);
        }

        foreach (var comparison in Comparisons)
        {
            hash.Add(comparison);
        }

        foreach (var effect in AddList)
        {
            hash.Add(effect);
        }

        foreach (var fact in DeleteList)
        {
            hash.Add(fact);
        }

        return hash.ToHashCode();
    }

    /// <summary>Direct field assignment for an already-shape-valid copy (see <see cref="StandardizeApart"/>) — skips re-running the public constructor's contracts.</summary>
    private OperatorSchema(
        string name,
        ImmutableArray<Variable> parameters,
        ImmutableArray<Fact> preconditions,
        ImmutableArray<Comparison> comparisons,
        ImmutableArray<Fact> plainAdds,
        ImmutableArray<Effect> addList,
        ImmutableArray<Fact> deleteList,
        ActionCost cost)
    {
        Name = name;
        Parameters = parameters;
        Preconditions = preconditions;
        Comparisons = comparisons;
        PlainAdds = plainAdds;
        _addList = addList;
        DeleteList = deleteList;
        Cost = cost;
    }

    /// <summary>
    /// Returns a copy of this schema with <paramref name="comparisons"/> beside its preconditions. A
    /// step applies only when every one of them is true. Each variable they use must occur in a
    /// precondition, which registration checks. The <c>backward</c> strategy refuses a schema that
    /// compares numbers.
    /// </summary>
    /// <param name="comparisons">The comparisons, in the order they are written.</param>
    public OperatorSchema WithComparisons(IEnumerable<Comparison> comparisons)
    {
        ArgumentNullException.ThrowIfNull(comparisons);

        var array = comparisons.ToImmutableArray();
        if (array.Contains(null!))
        {
            throw new ArgumentException("Comparisons must not contain null.", nameof(comparisons));
        }

        return new OperatorSchema(Name, Parameters, Preconditions, array, PlainAdds, AddList, DeleteList, Cost);
    }

    /// <summary>
    /// Returns a copy of this schema with <paramref name="addList"/> in place of its current one.
    /// Unlike the constructor, this can add facts with computed numbers, such as
    /// <c>hp(?e, ?h - 3)</c>. Each variable of a sum must occur in a precondition, which registration
    /// checks. The <c>backward</c> strategy refuses a schema that computes numbers.
    /// </summary>
    /// <param name="addList">The effects, in the order they are written.</param>
    public OperatorSchema WithAddList(IEnumerable<Effect> addList)
    {
        ArgumentNullException.ThrowIfNull(addList);

        var array = addList.ToImmutableArray();
        if (array.Contains(null!))
        {
            throw new ArgumentException("Effects must not contain null.", nameof(addList));
        }

        return new OperatorSchema(Name, Parameters, Preconditions, Comparisons, PlainOf(array), array, DeleteList, Cost);
    }

    private static ImmutableArray<Fact> PlainOf(ImmutableArray<Effect> addList) =>
        [.. addList.OfType<FactEffect>().Select(static effect => effect.Fact)];

    /// <summary>
    /// Returns a fresh-variable copy of this schema: one <see cref="Renaming"/> instance applied
    /// across <see cref="Parameters"/>, <see cref="Preconditions"/>, <see cref="AddList"/>, and
    /// <see cref="DeleteList"/>, so a variable shared between a precondition and an effect in this
    /// schema is renamed to the same fresh variable in the copy, while nothing is shared with this
    /// schema or with any other copy. <see cref="Cost"/> transfers untouched — the same
    /// <see cref="ActionCost"/> instance, since a <see cref="ComputedCost"/> finds its arguments by
    /// parameter name, and a renamed parameter keeps its name.
    /// </summary>
    public OperatorSchema StandardizeApart()
    {
        var renaming = Renaming.CreateFresh();
        return Comparisons.IsEmpty && !Computes
            ? new OperatorSchema(
                Name,
                Parameters.Select(renaming.Rename).ToImmutableArray(),
                Preconditions.Select(renaming.Apply).ToImmutableArray(),
                Comparisons,
                PlainAdds.Select(renaming.Apply).ToImmutableArray(),
                default,
                DeleteList.Select(renaming.Apply).ToImmutableArray(),
                Cost)
            : RenamedWithNumbers(renaming);
    }

    // Apart from StandardizeApart, so that a schema without numbers does not pay for these closures.
    private OperatorSchema RenamedWithNumbers(Renaming renaming)
    {
        ImmutableArray<Effect> addList = [.. AddList.Select(effect => effect.Renamed(renaming))];
        return new OperatorSchema(
            Name,
            Parameters.Select(renaming.Rename).ToImmutableArray(),
            Preconditions.Select(renaming.Apply).ToImmutableArray(),
            Comparisons.Select(comparison => comparison.Renamed(renaming)).ToImmutableArray(),
            PlainOf(addList),
            addList,
            DeleteList.Select(renaming.Apply).ToImmutableArray(),
            Cost);
    }
}