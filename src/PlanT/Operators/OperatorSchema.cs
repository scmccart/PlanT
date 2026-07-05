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
    public string Name { get; }

    public ImmutableArray<Variable> Parameters { get; }

    public ImmutableArray<Fact> Preconditions { get; }

    public ImmutableArray<Fact> AddList { get; }

    public ImmutableArray<Fact> DeleteList { get; }

    /// <summary>The cost of applying this operator; defaults to <see cref="StaticCost"/> of 1 when unspecified.</summary>
    public ActionCost Cost { get; }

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