using System.Collections.Immutable;
using System.Linq;

using PlanT.Terms;

namespace PlanT.States;

/// <summary>
/// An immutable set of ground facts under the closed-world assumption, indexed by functor/arity.
/// The store *is* the state: there is no separate mutable database object, only values and the
/// derivations (<see cref="Add"/>, <see cref="Remove"/>, <see cref="Apply"/>) that produce new
/// ones sharing structure with their parent.
/// </summary>
/// <remarks>
/// Backed by an <see cref="ImmutableDictionary{TKey,TValue}"/> from <see cref="FunctorKey"/> to an
/// <see cref="ImmutableHashSet{T}"/> bucket of <see cref="GroundFact"/>s. A derivation touches only
/// the buckets named by its deletes/adds; every other bucket is shared by reference with the
/// parent, so discarding a derived state is ordinary garbage collection and every state is safe to
/// share across threads without locking — there is no mutation to lock against. Every admission
/// point accepts <see cref="GroundFact"/> only, so groundness is a compile-time property of the
/// argument, not a runtime check (see
/// docs/reference/make-illegal-states-unrepresentable.md). Redundant transitions — deleting an
/// absent fact, adding a present one — are silent no-ops (pure set semantics; Open Question 1 in
/// the design).
/// </remarks>
public sealed class State
{
    private readonly ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>> _buckets;

    private State(ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>> buckets)
    {
        _buckets = buckets;
    }

    /// <summary>
    /// The functor/arity index, exposed to the assembly for the query engine (Task 3) and value
    /// semantics (Task 2) to build on directly, and for tests to assert structural sharing via
    /// <see cref="object.ReferenceEquals(object?, object?)"/> on untouched buckets.
    /// </summary>
    internal ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>> Buckets => _buckets;

    public static State Empty { get; } = new(ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>>.Empty);

    /// <summary>Builds a state from a fact enumeration; duplicate facts are deduplicated (set semantics).</summary>
    public static State From(IEnumerable<GroundFact> facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var state = Empty;
        foreach (var fact in facts)
        {
            state = state.Add(fact);
        }

        return state;
    }

    /// <summary>Returns a derived state with <paramref name="fact"/> present; a no-op if already present.</summary>
    public State Add(GroundFact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);

        var key = KeyOf(fact);
        var bucket = _buckets.TryGetValue(key, out var existing) ? existing : ImmutableHashSet<GroundFact>.Empty;
        return bucket.Contains(fact) ? this : new State(_buckets.SetItem(key, bucket.Add(fact)));
    }

    /// <summary>Returns a derived state with <paramref name="fact"/> absent; a no-op if already absent.</summary>
    public State Remove(GroundFact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);

        var key = KeyOf(fact);
        if (!_buckets.TryGetValue(key, out var bucket) || !bucket.Contains(fact))
        {
            return this;
        }

        var remaining = bucket.Remove(fact);
        var buckets = remaining.IsEmpty ? _buckets.Remove(key) : _buckets.SetItem(key, remaining);
        return new State(buckets);
    }

    /// <summary>
    /// Returns <c>(this − deletes) ∪ adds</c>, deletes applied before adds — a fact present in both
    /// lists ends up present in the result.
    /// </summary>
    public State Apply(IEnumerable<GroundFact> deletes, IEnumerable<GroundFact> adds)
    {
        ArgumentNullException.ThrowIfNull(deletes);
        ArgumentNullException.ThrowIfNull(adds);

        var state = this;
        foreach (var fact in deletes)
        {
            state = state.Remove(fact);
        }

        foreach (var fact in adds)
        {
            state = state.Add(fact);
        }

        return state;
    }

    public bool Contains(GroundFact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);

        return _buckets.TryGetValue(KeyOf(fact), out var bucket) && bucket.Contains(fact);
    }

    public int Count => _buckets.Values.Sum(static bucket => bucket.Count);

    public IEnumerable<GroundFact> Facts => _buckets.Values.SelectMany(static bucket => bucket);

    private static FunctorKey KeyOf(GroundFact fact) => new(fact.Functor, fact.Arguments.Length);
}