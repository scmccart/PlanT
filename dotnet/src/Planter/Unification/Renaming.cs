using Planter.Terms;

namespace Planter.Unification;

/// <summary>
/// Standardize-apart renaming: applying one instance across a set of facts maps every occurrence
/// of the same variable to the same fresh variable, while two instances never share a fresh
/// variable — not with each other, and not with any host-created (generation 0) variable.
/// </summary>
/// <remarks>
/// Freshness is typed identity, not a naming convention (design decision 5): a fresh copy of
/// <c>?tree</c> keeps its <c>Name</c> and draws a new <c>Generation</c> from a single
/// process-wide counter via <see cref="Interlocked.Increment(ref long)"/>, which is what makes
/// generated variables pairwise distinct across threads and concurrent planning sessions without
/// any coordination between <see cref="Renaming"/> instances. Re-renaming an already-generated
/// variable replaces its generation rather than stacking provenance — a renamed <c>?tree#5</c>
/// becomes <c>?tree#&lt;new&gt;</c>, not a nested record of prior generations. Consistency is
/// per-instance: the private <c>Dictionary&lt;Variable, Variable&gt;</c> cache is a rename cache,
/// not a substitution, and instances are created per use and never shared — only the counter is
/// global.
/// </remarks>
public sealed class Renaming
{
    private static long _generationCounter;

    private readonly Dictionary<Variable, Variable> _renamed = [];

    private Renaming()
    {
    }

    /// <summary>Creates a new, empty renaming instance — every prior <see cref="Rename"/> cache starts blank.</summary>
    public static Renaming CreateFresh() => new();

    /// <summary>
    /// Returns a fresh copy of <paramref name="variable"/>: same <c>Name</c>, a new
    /// <c>Generation</c> drawn from the process-wide counter. Every occurrence of the same
    /// variable (by value — including an already-generated one) passed to this instance returns
    /// the same fresh variable.
    /// </summary>
    public Variable Rename(Variable variable)
    {
        if (_renamed.TryGetValue(variable, out var fresh))
        {
            return fresh;
        }

        var generation = (int)Interlocked.Increment(ref _generationCounter);
        fresh = new Variable(variable.Name, generation);
        _renamed[variable] = fresh;
        return fresh;
    }

    /// <summary>Renames <paramref name="term"/> if it is a <see cref="Variable"/>; a <see cref="Constant"/> passes through unchanged.</summary>
    public Term Apply(Term term) => term is Variable variable ? Rename(variable) : term;

    /// <summary>Renames every variable argument, leaving constants untouched; a ground fact is returned unchanged.</summary>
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
}