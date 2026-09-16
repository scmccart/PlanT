using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

using PlanT.Terms;

namespace PlanT.Unification;

/// <summary>
/// Persistent bindings <c>Variable ↦ Term</c>, backed by an <see cref="ImmutableDictionary{TKey,TValue}"/>.
/// Extending a substitution (<see cref="Bind"/>) returns a new value sharing structure with its
/// parent, which is what makes a choice point "keep the old reference" and backtracking free.
/// </summary>
/// <remarks>
/// Bindings may chain (<c>?log ↦ ?tree ↦ oak3</c>). <see cref="Walk"/> dereferences a term through
/// the chain to its end (a constant or an unbound variable) lazily, at read time — v1 does no path
/// compression. <see cref="Bind"/> is <c>internal</c>: only the unifier (Epic 01 Task 5) may extend
/// a substitution, and only with an already-walked (unbound) variable, which is what keeps every
/// stored chain finite and rules out cycles like <c>{?x↦?y, ?y↦?x}</c>.
/// </remarks>
public sealed class Substitution : IEquatable<Substitution>
{
    /// <summary>
    /// Binding count above which <see cref="Equals(Substitution?)"/> and <see cref="GetHashCode"/>
    /// switch from walking each key directly to one memoized resolution pass per side. Below it the
    /// two scratch dictionaries cost more than the re-walks they save — the same trade-off the Rust
    /// port measured at 32 frames; confirmed against <c>SubstitutionEqualityBenchmarks</c>.
    /// </summary>
    private const int ResolutionCacheThreshold = 32;

    private readonly ImmutableDictionary<Variable, Term> _bindings;

    private Substitution(ImmutableDictionary<Variable, Term> bindings)
    {
        _bindings = bindings;
    }

    /// <summary>The empty substitution — no bindings.</summary>
    public static Substitution Empty { get; } = new(ImmutableDictionary<Variable, Term>.Empty);

    /// <summary>The number of direct bindings held (not the length of any chain).</summary>
    public int Count => _bindings.Count;

    /// <summary>Dereferences a binding chain until it reaches a constant or an unbound variable.</summary>
    public Term Walk(Term term)
    {
        while (term is Variable variable && _bindings.TryGetValue(variable, out var bound))
        {
            term = bound;
        }

        return term;
    }

    /// <summary>
    /// Full replacement of <paramref name="term"/> under this substitution. Terms are flat
    /// (a <see cref="Constant"/> or a <see cref="Variable"/>), so replacement is exactly walking
    /// the binding chain to its end.
    /// </summary>
    public Term Apply(Term term) => Walk(term);

    /// <summary>Applies this substitution to every argument, leaving unbound ones untouched.</summary>
    public Fact Apply(Fact fact)
    {
        if (fact.IsGround)
        {
            return fact;
        }

        Term[]? arguments = null;
        for (var i = 0; i < fact.Arguments.Length; i++)
        {
            var original = fact.Arguments[i];
            var applied = Apply(original);
            if (!ReferenceEquals(original, applied))
            {
                arguments ??= [.. fact.Arguments];
                arguments[i] = applied;
            }
        }

        return arguments is null ? fact : new Fact(fact.Functor, arguments);
    }

    /// <summary>Looks up a variable's direct binding, without following further chain links.</summary>
    public bool TryGetBinding(Variable variable, [NotNullWhen(true)] out Term? term) =>
        _bindings.TryGetValue(variable, out term);

    /// <summary>
    /// Returns a new substitution extending this one with <c>variable ↦ term</c>; this instance is
    /// untouched. Only the unifier (Epic 01 Task 5) calls this, and only with a walked (unbound)
    /// variable.
    /// </summary>
    internal Substitution Bind(Variable variable, Term term) => new(_bindings.SetItem(variable, term));

    /// <summary>
    /// Structural equality by <em>walked resolution</em> (<see href="../../../../docs/adr/0006-substitution-equality-is-walked-resolution.md">ADR-0006</see>):
    /// two substitutions are equal iff they bind the same set of variables and every bound variable
    /// <see cref="Walk"/>s to the same term (a constant or an unbound variable) in both. The shape
    /// of the chains is a consequence of unification order and carries no meaning, so
    /// <c>{?x ↦ ?y, ?y ↦ a}</c> equals <c>{?x ↦ a, ?y ↦ a}</c>; <c>{?x ↦ ?y}</c> and
    /// <c>{?x ↦ ?z}</c> (both unbound) are unequal, as are <c>{?x ↦ ?y}</c> and <c>{}</c>.
    /// Order-independent.
    /// </summary>
    /// <remarks>
    /// Below <see cref="ResolutionCacheThreshold"/> bindings each key is compared directly, and
    /// only a key whose raw bindings differ is walked: identical raw bindings cost exactly the
    /// lookups the raw comparison always did, so the common case (the same map on both sides) is
    /// not slower. Skipping the walk there is sound because a shared raw term is either a constant,
    /// which walks to itself, or a variable that is a key on both sides (the key sets are identical
    /// whenever the loop completes, the counts being equal) and so is compared on its own turn, or
    /// a key on neither and hence the same unbound terminal. Above the threshold, walking each key
    /// of a long chain from scratch would be quadratic, so each side runs one memoized
    /// <see cref="ResolvedBindings"/> pass instead. Keys are exactly the bound variables and chains
    /// are acyclic by construction (see the type's remarks), so neither path needs a cycle guard.
    /// </remarks>
    public bool Equals(Substitution? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (_bindings.Count != other._bindings.Count)
        {
            return false;
        }

        if (_bindings.Count <= ResolutionCacheThreshold)
        {
            foreach (var (variable, term) in _bindings)
            {
                if (!other._bindings.TryGetValue(variable, out var otherTerm))
                {
                    return false;
                }

                // Identical raw bindings need no walk: a shared next variable is either a key on
                // both sides, compared on its own turn, or unbound on both, the same terminal. So
                // the common case (same map, no chains) costs exactly the lookups it always did.
                // Walk(variable) is Walk(term) for a bound variable, so start from the term in hand.
                if (!term.Equals(otherTerm) && !Walk(term).Equals(other.Walk(otherTerm)))
                {
                    return false;
                }
            }

            return true;
        }

        var mine = ResolvedBindings();
        var theirs = other.ResolvedBindings();
        foreach (var (variable, resolved) in mine)
        {
            if (!theirs.TryGetValue(variable, out var otherResolved) || !resolved.Equals(otherResolved))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as Substitution);

    // Hashes the walked term per key so that substitutions equal by resolution hash alike.
    // Order-independent: bindings come from an unordered map, so combine per-entry hashes with
    // XOR rather than HashCode.Add, which is sensitive to enumeration order.
    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = 0;
        if (_bindings.Count <= ResolutionCacheThreshold)
        {
            foreach (var (variable, term) in _bindings)
            {
                hash ^= HashCode.Combine(variable, Walk(term));
            }

            return hash;
        }

        foreach (var (variable, resolved) in ResolvedBindings())
        {
            hash ^= HashCode.Combine(variable, resolved);
        }

        return hash;
    }

    /// <summary>
    /// Every bound variable paired with its walked terminal, computed in one pass: each chain is
    /// followed with direct lookups until it reaches a constant, an unbound variable, or a variable
    /// already resolved, and the terminal is then recorded for every variable on the path. Each
    /// binding is therefore visited a bounded number of times, making the pass linear in
    /// dictionary lookups where a per-key <see cref="Walk"/> would be quadratic on a long chain. Unbound terminals are never
    /// keys; they appear only as values, exactly as <see cref="Walk"/> returns them.
    /// </summary>
    private Dictionary<Variable, Term> ResolvedBindings()
    {
        var resolved = new Dictionary<Variable, Term>(_bindings.Count);
        var path = new List<Variable>();

        foreach (var (variable, term) in _bindings)
        {
            if (resolved.ContainsKey(variable))
            {
                continue;
            }

            path.Clear();
            path.Add(variable);
            var current = term;
            while (current is Variable next)
            {
                if (resolved.TryGetValue(next, out var memoized))
                {
                    current = memoized;
                    break;
                }

                if (!_bindings.TryGetValue(next, out var bound))
                {
                    break; // Unbound terminal: `next` is itself the resolution.
                }

                path.Add(next);
                current = bound;
            }

            foreach (var onPath in path)
            {
                resolved[onPath] = current;
            }
        }

        return resolved;
    }

    /// <summary>Equivalent to <see cref="Equals(Substitution?)"/>, with <see langword="null"/> equal only to <see langword="null"/>.</summary>
    public static bool operator ==(Substitution? left, Substitution? right) =>
        left is null ? right is null : left.Equals(right);

    /// <summary>The negation of <see cref="operator ==(Substitution?, Substitution?)"/>.</summary>
    public static bool operator !=(Substitution? left, Substitution? right) => !(left == right);

    /// <summary>Renders every binding as <c>{?x ↦ oak3, ?y ↦ ?x}</c>, or <c>{}</c> when empty.</summary>
    public override string ToString() =>
        _bindings.IsEmpty
            ? "{}"
            : $"{{{string.Join(", ", _bindings.Select(static binding => $"{binding.Key} ↦ {binding.Value}"))}}}";
}