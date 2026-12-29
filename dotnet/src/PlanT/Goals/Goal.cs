using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Linq;

using PlanT.Numbers;
using PlanT.States;
using PlanT.Terms;
using PlanT.Unification;

namespace PlanT.Goals;

/// <summary>
/// An existential conjunction of facts: <c>log(?x) ∧ felled(?x)</c> asks whether some object
/// satisfies both conditions simultaneously — a shared variable is forced to the same binding
/// everywhere it appears — not whether each condition holds independently. A <see cref="Goal"/>
/// is check-only: it answers "does this state already satisfy me, and under what bindings",
/// never producing or consuming a plan (the planner's concern). A goal can also hold comparisons,
/// such as <c>?h &lt;= 0</c> in <c>hp(goblin, ?h), ?h &lt;= 0</c>: the same binding has to make every
/// condition a fact and every comparison true.
/// </summary>
/// <remarks>
/// Deliberately consumes only the fact store's
/// <see cref="State.Match(PlanT.Terms.Fact, PlanT.Unification.Substitution, System.Collections.Generic.IComparer{PlanT.Terms.GroundFact})"/>
/// surface, keeping this namespace a peer of <c>PlanT.Operators</c> rather than depending on it.
/// </remarks>
public sealed record Goal
{
    /// <summary>
    /// The conjunction's conditions, matched left to right in this order. Empty is legal: an
    /// empty goal is trivially satisfied by every state.
    /// </summary>
    public ImmutableArray<Fact> Conditions { get; }

    /// <summary>The comparisons that must be true under the binding that satisfies the conditions.</summary>
    public ImmutableArray<Comparison> Comparisons { get; }

    private Goal(ImmutableArray<Fact> conditions, ImmutableArray<Comparison> comparisons)
    {
        Conditions = conditions;
        Comparisons = comparisons;
    }

    /// <summary>Structural equality: same conditions and comparisons, in the same order.</summary>
    // ImmutableArray<T>'s default equality is reference/value-of-struct, not element-wise (see
    // Fact.Equals), so Conditions is compared by SequenceEqual here instead of relying on the
    // compiler-synthesized record equality.
    public bool Equals(Goal? other) =>
        other is not null
        && Conditions.SequenceEqual(other.Conditions)
        && Comparisons.SequenceEqual(other.Comparisons);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var condition in Conditions)
        {
            hash.Add(condition);
        }

        foreach (var comparison in Comparisons)
        {
            hash.Add(comparison);
        }

        return hash.ToHashCode();
    }

    /// <summary>Builds a goal from zero or more conditions; an empty list is legal.</summary>
    public static Goal Of(params Fact[] conditions)
    {
        ArgumentNullException.ThrowIfNull(conditions);

        if (Array.Exists(conditions, static condition => condition is null))
        {
            throw new ArgumentException("Goal conditions must not contain null.", nameof(conditions));
        }

        return new Goal(conditions.ToImmutableArray(), []);
    }

    /// <summary>
    /// Builds a goal from conditions and comparisons. The <c>backward</c> strategy refuses a goal with
    /// a comparison, and so do the forward strategies for now.
    /// </summary>
    /// <param name="conditions">The facts to achieve, in order.</param>
    /// <param name="comparisons">The comparisons on their variables, in order.</param>
    /// <exception cref="ArgumentException">
    /// A comparison uses a variable that occurs in no condition, so it could never be tested. The
    /// message names the first such variable.
    /// </exception>
    public static Goal WithComparisons(IEnumerable<Fact> conditions, IEnumerable<Comparison> comparisons)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        ArgumentNullException.ThrowIfNull(comparisons);

        var facts = conditions.ToImmutableArray();
        var compared = comparisons.ToImmutableArray();
        if (facts.Contains(null!))
        {
            throw new ArgumentException("Goal conditions must not contain null.", nameof(conditions));
        }

        if (compared.Contains(null!))
        {
            throw new ArgumentException("Goal comparisons must not contain null.", nameof(comparisons));
        }

        return FirstUnbound(facts, compared) is { } unbound
            ? throw new ArgumentException(UnboundMessage(unbound), nameof(comparisons))
            : new Goal(facts, compared);
    }

    // The first variable of the comparisons that no condition holds.
    internal static Variable? FirstUnbound(IReadOnlyList<Fact> conditions, IReadOnlyList<Comparison> comparisons) =>
        comparisons.SelectMany(static comparison => comparison.Variables)
            .FirstOrDefault(variable => !conditions.Any(fact => fact.Arguments.Contains(variable)));

    internal static string UnboundMessage(Variable unbound) =>
        $"The goal compares '{unbound}', which appears in none of its facts; add a condition that "
        + $"holds '{unbound}', or correct the name.";

    // The conditions that no fact of the state meets, each taken on its own, in order. A fact meets a
    // condition when it matches it and makes true every comparison whose variables all occur in it.
    internal IEnumerable<Fact> UnmetConditions(State state) =>
        Conditions.Where(condition => !state.MatchUnordered(condition, Substitution.Empty)
            .Any(found => ComparisonsOf(condition).All(comparison => comparison.HoldsUnder(found.Bindings))));

    // The comparisons with a variable or more, all of which occur in the condition.
    internal IEnumerable<Comparison> ComparisonsOf(Fact condition) =>
        Comparisons.Where(comparison =>
            comparison.Variables.Any()
            && comparison.Variables.All(variable => condition.Arguments.Contains(variable)));

    /// <summary>
    /// Lazily enumerates every solution to the conjunctive query: a backtracking, left-to-right
    /// fold over
    /// <see cref="State.Match(PlanT.Terms.Fact, PlanT.Unification.Substitution, System.Collections.Generic.IComparer{PlanT.Terms.GroundFact})"/>
    /// that threads each condition's extended substitution
    /// into the next, so a variable shared across conditions is forced to the same binding
    /// everywhere it appears. An empty goal yields exactly one solution,
    /// <see cref="Substitution.Empty"/>. Nothing is computed until the sequence is enumerated,
    /// and only as far as the caller pulls — a condition that fails prunes every condition after
    /// it without touching their candidates.
    /// </summary>
    public IEnumerable<Substitution> Satisfy(State state) => Satisfy(state, onCandidateEnumerated: null);

    /// <summary>
    /// Test-only instrumentation overload: threads <paramref name="onCandidateEnumerated"/>
    /// through to every
    /// <see cref="State.Match(PlanT.Terms.Fact, PlanT.Unification.Substitution, System.Collections.Generic.IComparer{PlanT.Terms.GroundFact})"/>
    /// call the fold makes, mirroring the hook
    /// <see cref="State"/> itself exposes for the same purpose. Internal — reachable only from
    /// this assembly and, via <c>InternalsVisibleTo</c>, the test assembly — so it proves laziness
    /// and short-circuiting precisely without widening the public surface.
    /// </summary>
    internal IEnumerable<Substitution> Satisfy(State state, Action? onCandidateEnumerated)
    {
        ArgumentNullException.ThrowIfNull(state);

        return SatisfyFrom(state, index: 0, Substitution.Empty, onCandidateEnumerated);
    }

    /// <summary>Takes the first solution from <see cref="Satisfy(State)"/>, if any.</summary>
    public bool IsSatisfiedBy(State state, [NotNullWhen(true)] out Substitution? bindings)
    {
        foreach (var solution in Satisfy(state))
        {
            bindings = solution;
            return true;
        }

        bindings = null;
        return false;
    }

    // Recursive iterator, one stack frame per condition depth (bounded by Conditions.Length):
    // condition[index] is matched under the substitution accumulated from every condition before
    // it, and each of its matches recurses into the rest of the conjunction before yielding —
    // the backtracking fold the design specifies. Reaching the end of the list (index ==
    // Conditions.Length) is the base case: the accumulated substitution is one full solution.
    // Laziness is inherited end to end from State.Match and C# iterator blocks: no candidate at
    // any depth is touched until the caller pulls far enough to need it.
    private IEnumerable<Substitution> SatisfyFrom(
        State state, int index, Substitution substitution, Action? onCandidateEnumerated)
    {
        if (index == Conditions.Length)
        {
            if (Comparisons.All(comparison => comparison.HoldsUnder(substitution)))
            {
                yield return substitution;
            }

            yield break;
        }

        foreach (var match in state.Match(Conditions[index], substitution, onCandidateEnumerated))
        {
            foreach (var solution in SatisfyFrom(state, index + 1, match.Bindings, onCandidateEnumerated))
            {
                yield return solution;
            }
        }
    }
}