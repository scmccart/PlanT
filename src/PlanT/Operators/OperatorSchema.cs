using System.Collections.Immutable;
using System.Linq;

using PlanT.Terms;
using PlanT.Unification;

namespace PlanT.Operators;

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

    /// <summary>The facts this operator asserts true when applied.</summary>
    public ImmutableArray<Fact> AddList { get; }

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
        AddList = addList.ToImmutableArray();
        DeleteList = deleteList.ToImmutableArray();
        Cost = cost ?? new StaticCost(new Cost(1));
    }

    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise (see
    // Fact.Equals), so every list member is compared by SequenceEqual here instead of relying on
    // the compiler-synthesized record equality. Cost is deliberately excluded: a ComputedCost
    // wraps a Func<> delegate whose equality is reference-based and cannot be made structural, and
    // two schemas are the same schema iff their STRIPS shape (name, parameters, preconditions,
    // add/delete lists) matches — a StaticCost/ComputedCost difference, or two ComputedCosts
    // wrapping different delegate instances, does not make them different schemas.
    /// <summary>
    /// Structural equality over the STRIPS shape (name, parameters, preconditions, add/delete
    /// lists) only — <see cref="Cost"/> is deliberately excluded; see the field remarks above.
    /// </summary>
    public bool Equals(OperatorSchema? other) =>
        other is not null
        && Name == other.Name
        && Parameters.SequenceEqual(other.Parameters)
        && Preconditions.SequenceEqual(other.Preconditions)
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

        foreach (var fact in AddList)
        {
            hash.Add(fact);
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
        ImmutableArray<Fact> addList,
        ImmutableArray<Fact> deleteList,
        ActionCost cost)
    {
        Name = name;
        Parameters = parameters;
        Preconditions = preconditions;
        AddList = addList;
        DeleteList = deleteList;
        Cost = cost;
    }

    /// <summary>
    /// Returns a fresh-variable copy of this schema: one <see cref="Renaming"/> instance applied
    /// across <see cref="Parameters"/>, <see cref="Preconditions"/>, <see cref="AddList"/>, and
    /// <see cref="DeleteList"/>, so a variable shared between a precondition and an effect in this
    /// schema is renamed to the same fresh variable in the copy, while nothing is shared with this
    /// schema or with any other copy. <see cref="Cost"/> transfers untouched — the same
    /// <see cref="ActionCost"/> instance, since a <see cref="ComputedCost"/> receives the
    /// accumulated substitution at evaluation time, which by then binds the renamed variables.
    /// </summary>
    public OperatorSchema StandardizeApart()
    {
        var renaming = Renaming.CreateFresh();
        return new OperatorSchema(
            Name,
            Parameters.Select(renaming.Rename).ToImmutableArray(),
            Preconditions.Select(renaming.Apply).ToImmutableArray(),
            AddList.Select(renaming.Apply).ToImmutableArray(),
            DeleteList.Select(renaming.Apply).ToImmutableArray(),
            Cost);
    }
}