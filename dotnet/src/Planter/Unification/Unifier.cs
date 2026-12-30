using Planter.Terms;

namespace Planter.Unification;

/// <summary>
/// Robinson's unification algorithm, minus the occurs check (safe to omit: facts are flat, so the
/// infinite-term case the check guards against is unrepresentable — see
/// <see href="../../../../docs/reference/unification.md">the unification reference</see>).
/// </summary>
/// <remarks>
/// Both sides are walked through the incoming substitution before any comparison or binding, which
/// is what makes binding cycles like <c>{?x↦?y, ?y↦?x}</c> impossible: only an already-walked
/// (hence unbound) variable is ever bound. Failure is <c>null</c>, never an exception — an
/// expected, routine outcome in the planner's inner loop, not an error.
/// </remarks>
public static class Unifier
{
    /// <summary>
    /// Unifies two terms under <paramref name="substitution"/>, returning the extended substitution
    /// or <c>null</c> on definite failure. The input substitution is never mutated.
    /// </summary>
    public static Substitution? Unify(Term a, Term b, Substitution substitution)
    {
        var walkedA = substitution.Walk(a);
        var walkedB = substitution.Walk(b);

        if (walkedA.Equals(walkedB))
        {
            return substitution;
        }

        if (walkedA is Variable variableA)
        {
            return substitution.Bind(variableA, walkedB);
        }

        if (walkedB is Variable variableB)
        {
            return substitution.Bind(variableB, walkedA);
        }

        return null;
    }

    /// <summary>
    /// Unifies two facts under <paramref name="substitution"/>: same functor and arity are
    /// required, else <c>null</c>, then the substitution threads left-to-right through argument
    /// pairs — each pair unifies under the substitution extended by every pair before it, so a
    /// binding made by an earlier argument constrains a later one.
    /// </summary>
    public static Substitution? Unify(Fact a, Fact b, Substitution substitution)
    {
        if (a.Functor != b.Functor || a.Arguments.Length != b.Arguments.Length)
        {
            return null;
        }

        var current = substitution;
        for (var i = 0; i < a.Arguments.Length; i++)
        {
            var next = Unify(a.Arguments[i], b.Arguments[i], current);
            if (next is null)
            {
                return null;
            }

            current = next;
        }

        return current;
    }
}