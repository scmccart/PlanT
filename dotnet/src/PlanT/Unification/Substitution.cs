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

    /// <summary>Structural equality: same set of variable-to-term bindings, order-independent.</summary>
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

        foreach (var (variable, term) in _bindings)
        {
            if (!other._bindings.TryGetValue(variable, out var otherTerm) || !term.Equals(otherTerm))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as Substitution);

    // Order-independent: bindings come from an unordered map, so combine per-entry hashes with
    // XOR rather than HashCode.Add, which is sensitive to enumeration order.
    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = 0;
        foreach (var (variable, term) in _bindings)
        {
            hash ^= HashCode.Combine(variable, term);
        }

        return hash;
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