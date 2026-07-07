using System.Collections.Immutable;
using System.Linq;

using PlanT.Operators;
using PlanT.Terms;

namespace PlanT.Plans;

/// <summary>
/// One ground operator instance in a returned plan: a schema name, its constant arguments in
/// schema parameter order, the ground preconditions/add/delete lists under the plan's final
/// substitution, and the cost actually incurred by applying it. Construction validates only local
/// *shape* — a non-empty name and non-null lists — mirroring <see cref="OperatorSchema"/>; the
/// planner (Epic 04's search, landing in later tasks) is the only producer and is responsible
/// for the semantic guarantee that every list here is ground.
/// </summary>
public sealed record PlanStep
{
    /// <summary>The originating schema's name.</summary>
    public string SchemaName { get; }

    /// <summary>The ground arguments, in schema parameter order.</summary>
    public ImmutableArray<Constant> Arguments { get; }

    /// <summary>The ground preconditions under the plan's final substitution.</summary>
    public ImmutableArray<GroundFact> Preconditions { get; }

    /// <summary>The ground add list under the plan's final substitution.</summary>
    public ImmutableArray<GroundFact> AddList { get; }

    /// <summary>The ground delete list under the plan's final substitution.</summary>
    public ImmutableArray<GroundFact> DeleteList { get; }

    /// <summary>The cost actually incurred by applying this step.</summary>
    public Cost Cost { get; }

    /// <summary>Constructs a plan step, validating only local shape — see the type remarks for the groundness guarantee.</summary>
    /// <param name="schemaName">The originating schema's name; must not be empty or whitespace.</param>
    /// <param name="arguments">The ground arguments, in schema parameter order.</param>
    /// <param name="preconditions">The ground preconditions under the plan's final substitution.</param>
    /// <param name="addList">The ground add list under the plan's final substitution.</param>
    /// <param name="deleteList">The ground delete list under the plan's final substitution.</param>
    /// <param name="cost">The cost actually incurred by applying this step.</param>
    /// <exception cref="ArgumentException"><paramref name="schemaName"/> is empty or whitespace.</exception>
    public PlanStep(
        string schemaName,
        IEnumerable<Constant> arguments,
        IEnumerable<GroundFact> preconditions,
        IEnumerable<GroundFact> addList,
        IEnumerable<GroundFact> deleteList,
        Cost cost)
    {
        if (string.IsNullOrWhiteSpace(schemaName))
        {
            throw new ArgumentException(
                $"Plan step schema name must not be empty or whitespace; got '{schemaName}'.", nameof(schemaName));
        }

        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(preconditions);
        ArgumentNullException.ThrowIfNull(addList);
        ArgumentNullException.ThrowIfNull(deleteList);

        SchemaName = schemaName;
        Arguments = arguments.ToImmutableArray();
        Preconditions = preconditions.ToImmutableArray();
        AddList = addList.ToImmutableArray();
        DeleteList = deleteList.ToImmutableArray();
        Cost = cost;
    }

    /// <summary>Structural equality across every field.</summary>
    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise (see
    // Fact.Equals), so every list member is compared by SequenceEqual here instead of relying on
    // the compiler-synthesized record equality.
    public bool Equals(PlanStep? other) =>
        other is not null
        && SchemaName == other.SchemaName
        && Arguments.SequenceEqual(other.Arguments)
        && Preconditions.SequenceEqual(other.Preconditions)
        && AddList.SequenceEqual(other.AddList)
        && DeleteList.SequenceEqual(other.DeleteList)
        && Cost.Equals(other.Cost);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SchemaName);
        foreach (var argument in Arguments)
        {
            hash.Add(argument);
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

        hash.Add(Cost);
        return hash.ToHashCode();
    }

    /// <summary>Renders reference notation: <c>ChopLog(oak3)</c>, or just the schema name when zero-arity.</summary>
    public override string ToString() =>
        Arguments.IsEmpty ? SchemaName : $"{SchemaName}({string.Join(", ", Arguments)})";
}