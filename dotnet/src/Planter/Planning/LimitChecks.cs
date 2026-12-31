using System.Collections.Immutable;
using System.Linq;

using Planter.Operators;
using Planter.Plans;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

namespace Planter.Planning;

// The two tests of whether a limit is broken: by the facts of a state, and by conditions that must
// all hold in one state. See "Limits" in docs/designs/planner.md.
internal static class LimitChecks
{
    // The first of `limits` that the start facts break.
    public static LimitBreach? StartBreach(IReadOnlyList<Limit> limits, State state)
    {
        foreach (var limit in limits)
        {
            if (BrokenIn(limit, state) is { } facts)
            {
                return new LimitBreach(limit, facts);
            }
        }

        return null;
    }

    // The first state after `initialState` that breaks one of `limits` when `steps` are applied in
    // order. `initialState` breaks none.
    public static LimitBreach? PlanBreach(IReadOnlyList<Limit> limits, State initialState, ImmutableArray<PlanStep> steps)
    {
        if (limits.Count == 0)
        {
            return null;
        }

        var state = initialState;
        for (var index = 0; index < steps.Length; index++)
        {
            var step = steps[index];
            state = state.Apply(step.DeleteList, step.AddList);
            foreach (var limit in limits)
            {
                // The state before kept the limit, so only an added fact can break it.
                if (step.AddList.Any(fact => CouldCount(limit, fact)) && BrokenIn(limit, state) is { } facts)
                {
                    return new LimitBreach(limit, facts, index, step);
                }
            }
        }

        return null;
    }

    // The first of `limits` that `conditions` break when they must all hold in one state, and the
    // conditions that show it, with the bindings of `theta` applied. It can miss a breach, and never
    // reports one that some binding would avoid.
    public static (Limit Limit, ImmutableArray<Fact> Conditions)? ConditionsBreach(
        IReadOnlyList<Limit> limits, IEnumerable<Fact> conditions, Substitution theta)
    {
        foreach (var limit in limits)
        {
            if (BrokenBy(limit, conditions, theta) is { } breaking)
            {
                return (limit, breaking);
            }
        }

        return null;
    }

    // The facts of `state` that break the limit, if any.
    internal static ImmutableArray<GroundFact>? BrokenIn(Limit limit, State state)
    {
        var matches = new List<(GroundFact Fact, int Pattern, Term[] Key)>();
        for (var index = 0; index < limit.Patterns.Length; index++)
        {
            foreach (var match in state.MatchUnordered(limit.Patterns[index], Substitution.Empty))
            {
                var key = limit.Key.Select(match.Bindings.Walk).ToArray();
                matches.Add((match.Fact, index, key));
            }
        }

        if (matches.Count <= limit.Count)
        {
            return null;
        }

        matches.Sort(static (a, b) =>
            ConditionOrder.CompareConditions(a.Fact, b.Fact) is var byFact && byFact != 0
                ? byFact
                : a.Pattern.CompareTo(b.Pattern));

        var groups = new Dictionary<Term[], List<GroundFact>>(KeyComparer.Instance);
        foreach (var (fact, _, key) in matches)
        {
            var group = GroupOf(groups, key);

            // One fact's matches come together, so only the last can be this fact again.
            if (group.Count > 0 && group[^1] == fact)
            {
                continue;
            }

            group.Add(fact);
            if (group.Count > limit.Count)
            {
                return [.. group];
            }
        }

        return null;
    }

    // The conditions that break the limit under `theta`, if any, with the bindings applied.
    internal static ImmutableArray<Fact>? BrokenBy(Limit limit, IEnumerable<Fact> conditions, Substitution theta)
    {
        var candidates = conditions.Where(condition => CouldCount(limit, condition)).Select(theta.Apply).ToList();
        if (candidates.Count <= limit.Count)
        {
            return null;
        }

        candidates.Sort(ConditionOrder.CompareConditions);

        var groups = new Dictionary<Term[], List<Fact>>(KeyComparer.Instance);
        foreach (var condition in candidates)
        {
            foreach (var pattern in limit.Patterns)
            {
                if (KeyOfInstance(limit, pattern, condition) is not { } key)
                {
                    continue;
                }

                var group = GroupOf(groups, key);
                if (group.All(other => CertainlyDiffer(other, condition)))
                {
                    group.Add(condition);
                    if (group.Count > limit.Count)
                    {
                        return [.. group];
                    }
                }
            }
        }

        return null;
    }

    private static List<T> GroupOf<T>(Dictionary<Term[], List<T>> groups, Term[] key)
    {
        if (!groups.TryGetValue(key, out var group))
        {
            group = [];
            groups.Add(key, group);
        }

        return group;
    }

    // The terms of `condition` that face the key, when `condition` is an instance of `pattern`:
    // when every fact it can become matches the pattern.
    private static Term[]? KeyOfInstance(Limit limit, Fact pattern, Fact condition)
    {
        if (!SameShape(pattern, condition))
        {
            return null;
        }

        var faced = new Dictionary<Variable, Term>();
        for (var i = 0; i < pattern.Arguments.Length; i++)
        {
            var wanted = pattern.Arguments[i];
            var term = condition.Arguments[i];
            if (wanted is Variable variable)
            {
                if (!faced.TryAdd(variable, term) && !faced[variable].Equals(term))
                {
                    return null;
                }
            }
            else if (!wanted.Equals(term))
            {
                return null;
            }
        }

        var key = new Term[limit.Key.Length];
        for (var i = 0; i < key.Length; i++)
        {
            if (!faced.TryGetValue(limit.Key[i], out var term))
            {
                return null;
            }

            key[i] = term;
        }

        return key;
    }

    private static bool CouldCount(Limit limit, Fact fact)
    {
        foreach (var pattern in limit.Patterns)
        {
            if (SameShape(pattern, fact))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SameShape(Fact a, Fact b) =>
        a.Functor == b.Functor && a.Arguments.Length == b.Arguments.Length;

    // Whether no binding can make the two conditions one fact. Two conditions that only a shared
    // variable keeps apart are not noticed.
    private static bool CertainlyDiffer(Fact a, Fact b) =>
        !SameShape(a, b)
        || a.Arguments.Zip(b.Arguments).Any(
            static pair => pair is (Constant x, Constant y) && !x.Equals(y));

    // The values of a limit's key, compared term by term.
    private sealed class KeyComparer : IEqualityComparer<Term[]>
    {
        public static readonly KeyComparer Instance = new();

        public bool Equals(Term[]? x, Term[]? y) => x.AsSpan().SequenceEqual(y);

        public int GetHashCode(Term[] key)
        {
            var hash = new HashCode();
            foreach (var term in key)
            {
                hash.Add(term);
            }

            return hash.ToHashCode();
        }
    }
}