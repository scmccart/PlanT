using System.Collections.Immutable;
using System.Linq;

using PlanT.Terms;
using PlanT.Unification;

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
/// <para>
/// Structural equality: two states are equal iff their fact sets are equal. The store-level
/// default ordering (Task 4) is query configuration, not state, and is excluded from both equality
/// and the hash. <see cref="Count"/> and <see cref="GetHashCode"/> are computed once at
/// construction — facts are immutable, so neither ever invalidates — and <see cref="Equals(State)"/>
/// short-circuits on count and hash before the O(n) set comparison.
/// </para>
/// </remarks>
public sealed class State : IEquatable<State>
{
    private readonly ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>> _buckets;
    private readonly IComparer<GroundFact>? _defaultOrdering;
    private readonly int _hash;

    private State(
        ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>> buckets,
        IComparer<GroundFact>? defaultOrdering = null)
    {
        _buckets = buckets;
        _defaultOrdering = defaultOrdering;
        Count = buckets.Values.Sum(static bucket => bucket.Count);
        _hash = ComputeHash(buckets);
    }

    /// <summary>
    /// The functor/arity index, exposed to the assembly for the query engine (Task 3) and value
    /// semantics (Task 2) to build on directly, and for tests to assert structural sharing via
    /// <see cref="object.ReferenceEquals(object?, object?)"/> on untouched buckets.
    /// </summary>
    internal ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>> Buckets => _buckets;

    /// <summary>
    /// The store-level default candidate ordering. Not yet reachable from the public API — Task 4
    /// adds <c>WithDefaultOrdering</c> and threads inheritance through <see cref="Add"/>,
    /// <see cref="Remove"/>, and <see cref="Apply"/> — but the field lands with the private
    /// constructor now, excluded from equality and hashing, so Task 4 builds on this shape rather
    /// than reshaping it.
    /// </summary>
    internal IComparer<GroundFact>? DefaultOrdering => _defaultOrdering;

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

    /// <summary>The total fact count across all buckets, cached at construction.</summary>
    public int Count { get; }

    public IEnumerable<GroundFact> Facts => _buckets.Values.SelectMany(static bucket => bucket);

    /// <summary>
    /// Answers <paramref name="pattern"/> against this state under <paramref name="substitution"/>,
    /// lazily yielding a <see cref="QueryMatch"/> per matching fact with the substitution extended
    /// to carry the bindings that made it match. The input substitution is never mutated; each
    /// yielded <see cref="QueryMatch.Bindings"/> extends it independently, which is what lets a
    /// caller thread the result of one query into the next as a conjunctive condition.
    /// </summary>
    /// <remarks>
    /// <paramref name="pattern"/> is applied under <paramref name="substitution"/> first (a
    /// condition like <c>near(agent, ?tree)</c> may already be partially or fully ground under
    /// accumulated bindings). If the applied pattern is ground, the closed-world answer is a
    /// membership check — one <see cref="QueryMatch"/> with the substitution unchanged if present,
    /// none if absent — with no unification and no bucket touched. Otherwise only the pattern's own
    /// <c>(functor, arity)</c> bucket is enumerated (a missing bucket is zero candidates and zero
    /// work) and unified candidate by candidate; a caller that stops at the first success — the
    /// common case — pays for one unification, not the bucket, because enumeration is lazy end to
    /// end.
    /// </remarks>
    public IEnumerable<QueryMatch> Match(Fact pattern, Substitution substitution) =>
        Match(pattern, substitution, onCandidateEnumerated: null);

    /// <summary>
    /// Test-only instrumentation hook: <paramref name="onCandidateEnumerated"/> fires once per
    /// candidate the non-ground path pulls from the bucket, before unification is attempted against
    /// it. Internal rather than a public parameter or a shared static counter — a callback keeps
    /// index-discipline and laziness assertions precise and thread-isolated per call, without
    /// widening the public surface or leaving global mutable state for concurrent tests to trip
    /// over. The ground fast path never invokes it: no candidate is ever enumerated there.
    /// </summary>
    internal IEnumerable<QueryMatch> Match(Fact pattern, Substitution substitution, Action? onCandidateEnumerated)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(substitution);

        return MatchIterator(pattern, substitution, onCandidateEnumerated);
    }

    private IEnumerable<QueryMatch> MatchIterator(Fact pattern, Substitution substitution, Action? onCandidateEnumerated)
    {
        var applied = substitution.Apply(pattern);

        if (applied.TryGround(out var ground))
        {
            if (Contains(ground))
            {
                yield return new QueryMatch(ground, substitution);
            }

            yield break;
        }

        if (!_buckets.TryGetValue(KeyOf(applied), out var bucket))
        {
            yield break;
        }

        foreach (var candidate in bucket)
        {
            onCandidateEnumerated?.Invoke();

            var extended = Unifier.Unify(applied, candidate, substitution);
            if (extended is not null)
            {
                yield return new QueryMatch(candidate, extended);
            }
        }
    }

    // Cheapest checks first: count, then the cached hash, then bucket-key count, all O(1)/O(buckets)
    // before falling back to the O(n) per-bucket set comparison. Buckets are keyed deterministically
    // by (functor, arity) and never left empty (Remove drops an emptied key), so two states with the
    // same fact set have exactly the same bucket keys — comparing bucket-by-bucket is equivalent to,
    // and cheaper than, materializing and comparing the flat fact sets.
    public bool Equals(State? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (Count != other.Count || _hash != other._hash || _buckets.Count != other._buckets.Count)
        {
            return false;
        }

        foreach (var (key, bucket) in _buckets)
        {
            if (!other._buckets.TryGetValue(key, out var otherBucket) || !bucket.SetEquals(otherBucket))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as State);

    public override int GetHashCode() => _hash;

    public static bool operator ==(State? left, State? right) => left is null ? right is null : left.Equals(right);

    public static bool operator !=(State? left, State? right) => !(left == right);

    // Fact, not GroundFact: Match's non-ground path needs the same key derivation for the applied
    // pattern (which may still carry variables), and GroundFact's own calls widen without a cast.
    private static FunctorKey KeyOf(Fact fact) => new(fact.Functor, fact.Arguments.Length);

    // Order-independent: bucket and dictionary enumeration order are unspecified, so combine
    // per-fact hashes with XOR rather than HashCode.Add, which is sensitive to enumeration order
    // (mirrors Substitution.GetHashCode). Computed once here, at the single construction path, so
    // every State instance carries an already-final hash.
    private static int ComputeHash(ImmutableDictionary<FunctorKey, ImmutableHashSet<GroundFact>> buckets)
    {
        var hash = 0;
        foreach (var bucket in buckets.Values)
        {
            foreach (var fact in bucket)
            {
                hash ^= fact.GetHashCode();
            }
        }

        return hash;
    }
}