using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Planter.Terms;

namespace Planter.ScenarioTests;

/// <summary>
/// The canonical fact order (docs/designs/planner.md, "The Canonical Condition Order"),
/// specialized to <see cref="GroundFact"/>: no variable arm is needed because a
/// <see cref="GroundFact"/>'s arguments are always <see cref="Constant"/>s.
/// </summary>
/// <remarks>
/// This is a from-scratch, test-only port, not a reuse of <c>Planter.Planning.ConditionOrder</c> —
/// that type is <c>internal</c> to the <c>Planter</c> assembly with no
/// <c>InternalsVisibleTo</c> grant to this test project, and adding one would be a production
/// change outside this task's scope (design "The <c>nodesExpanded</c> expectation": "otherwise
/// implement it in test code only, identically in both languages"). It is mirrored line-for-line
/// in <c>rust/crates/planter-planner/tests/corpus/ordering.rs</c>'s <c>compare_canonical</c>.
/// </remarks>
internal static class CanonicalFactOrder
{
    public static int Compare(GroundFact a, GroundFact b)
    {
        var functor = CompareCodePoint(a.Functor, b.Functor);
        if (functor != 0)
        {
            return functor;
        }

        var arity = a.Arguments.Length.CompareTo(b.Arguments.Length);
        if (arity != 0)
        {
            return arity;
        }

        for (var i = 0; i < a.Arguments.Length; i++)
        {
            var comparison = CompareConstants((Constant)a.Arguments[i], (Constant)b.Arguments[i]);
            if (comparison != 0)
            {
                return comparison;
            }
        }

        return 0;
    }

    private static int CompareConstants(Constant a, Constant b)
    {
        var rankOrder = VariantRank(a).CompareTo(VariantRank(b));
        if (rankOrder != 0)
        {
            return rankOrder;
        }

        return a switch
        {
            StringConstant stringA => CompareCodePoint(stringA.Value, ((StringConstant)b).Value),
            LongConstant longA => longA.Value.CompareTo(((LongConstant)b).Value),
            DoubleConstant doubleA => NormalizeZero(doubleA.Value).CompareTo(NormalizeZero(((DoubleConstant)b).Value)),
            BoolConstant boolA => boolA.Value.CompareTo(((BoolConstant)b).Value),
            _ => throw new InvalidOperationException(
                $"Constant is a closed union of four variants; got an unrecognized '{a.GetType()}'."),
        };
    }

    private static int VariantRank(Constant constant) =>
        constant switch
        {
            StringConstant => 0,
            LongConstant => 1,
            DoubleConstant => 2,
            BoolConstant => 3,
            _ => throw new InvalidOperationException(
                $"Constant is a closed union of four variants; got an unrecognized '{constant.GetType()}'."),
        };

    private static double NormalizeZero(double value) => value == 0.0 ? 0.0 : value;

    private static int CompareCodePoint(string a, string b)
    {
        var enumeratorA = a.EnumerateRunes();
        var enumeratorB = b.EnumerateRunes();

        while (true)
        {
            var hasA = enumeratorA.MoveNext();
            var hasB = enumeratorB.MoveNext();

            if (!hasA || !hasB)
            {
                return hasA == hasB ? string.CompareOrdinal(a, b) : hasA.CompareTo(hasB);
            }

            var comparison = enumeratorA.Current.Value.CompareTo(enumeratorB.Current.Value);
            if (comparison != 0)
            {
                return comparison;
            }
        }
    }
}

/// <summary>
/// The comparer form of <see cref="CanonicalFactOrder"/>, optionally reversed — used to build the
/// "canonical order ascending" and "canonical order reversed" cases of the eleven orderings a
/// <c>nodesExpanded</c> pin is checked under.
/// </summary>
internal sealed class CanonicalFactComparer : IComparer<GroundFact>
{
    public static readonly CanonicalFactComparer Ascending = new(reversed: false);
    public static readonly CanonicalFactComparer Reversed = new(reversed: true);

    private readonly bool _reversed;

    private CanonicalFactComparer(bool reversed) => _reversed = reversed;

    public int Compare(GroundFact? x, GroundFact? y)
    {
        var comparison = CanonicalFactOrder.Compare(x!, y!);
        return _reversed ? -comparison : comparison;
    }
}

/// <summary>
/// The seeded-shuffle derivation (corpus/FORMAT.md, "The eight shuffles are part of the shared
/// contract"), ported constant-by-constant and mirrored identically in
/// <c>rust/crates/planter-planner/tests/corpus/ordering.rs</c>.
/// </summary>
internal static class ShuffleDerivation
{
    private const ulong FnvOffsetBasis = 0xCBF29CE484222325UL;
    private const ulong FnvPrime = 0x100000001B3UL;
    private const ulong GoldenGamma = 0x9E3779B97F4A7C15UL;
    private const ulong XorshiftMultiplier = 0x2545F4914F6CDD1DUL;

    public static ulong Fnv1a64(string name)
    {
        var hash = FnvOffsetBasis;
        foreach (var b in Encoding.UTF8.GetBytes(name))
        {
            unchecked
            {
                hash ^= b;
                hash *= FnvPrime;
            }
        }

        return hash;
    }

    public static ulong ShuffleSeed(string name, int shuffleIndex)
    {
        var s0 = Fnv1a64(name);
        ulong seed;
        unchecked
        {
            seed = s0 ^ ((ulong)(shuffleIndex + 1) * GoldenGamma);
        }

        return ReplaceZeroSeed(seed);
    }

    /// <summary>
    /// xorshift64* has 0 as a fixed point; the golden-ratio constant is an arbitrary nonzero
    /// replacement, per corpus/FORMAT.md. Factored out from <see cref="ShuffleSeed"/> so the
    /// replacement rule is directly testable against a raw seed of 0, independent of any
    /// (name, index) pair that happens to hash to zero.
    /// </summary>
    public static ulong ReplaceZeroSeed(ulong seed) => seed == 0 ? GoldenGamma : seed;

    private static ulong XorshiftNext(ref ulong state)
    {
        var x = state;
        unchecked
        {
            x ^= x >> 12;
            x ^= x << 25;
            x ^= x >> 27;
            state = x;
            return x * XorshiftMultiplier;
        }
    }

    /// <summary>
    /// A Fisher-Yates walk from the end over <paramref name="length"/> elements, seeded by
    /// <paramref name="seed"/>: <c>result[j]</c> is the original index now sitting at position
    /// <c>j</c>.
    /// </summary>
    public static int[] FisherYatesPermutation(ulong seed, int length)
    {
        var permutation = new int[length];
        for (var i = 0; i < length; i++)
        {
            permutation[i] = i;
        }

        var state = seed;
        for (var j = length - 1; j >= 1; j--)
        {
            var draw = (int)(XorshiftNext(ref state) % (ulong)(j + 1));
            (permutation[j], permutation[draw]) = (permutation[draw], permutation[j]);
        }

        return permutation;
    }
}

/// <summary>One of the eleven orderings a <c>nodesExpanded</c> pin is checked under.</summary>
internal sealed record OrderingCase(string Label, IComparer<GroundFact>? Ordering, IReadOnlyList<GroundFact>? Permutation);

/// <summary>
/// Builds the eleven <see cref="OrderingCase"/>s a <c>nodesExpanded</c> pin is checked under, and
/// the comparison-and-message logic used to check them (corpus/FORMAT.md, "Optional node-count
/// pin" / "The <c>nodesExpanded</c> expectation"). Mirrors
/// <c>rust/crates/planter-planner/tests/corpus/ordering.rs</c>.
/// </summary>
internal static class NodesExpandedInvariance
{
    /// <summary>
    /// Builds the default, canonical-ascending, canonical-reversed, and eight seeded-shuffle
    /// cases for a scenario named <paramref name="scenarioName"/> over <paramref name="facts"/>.
    /// The default case supplies no comparer. The planner then tries a condition's matching facts
    /// in the canonical condition order, ascending, so the default case gives the same result as
    /// the canonical-ascending case. The two differ only in how the planner gets there: with no
    /// ordering in one, and with a host ordering that ranks no two facts equal in the other.
    /// </summary>
    public static IReadOnlyList<OrderingCase> BuildCases(IEnumerable<GroundFact> facts, string scenarioName)
    {
        var canonical = facts.OrderBy(static f => f, CanonicalFactComparer.Ascending).ToArray();

        var cases = new List<OrderingCase>(11)
        {
            new("default", null, null),
            new("canonical order ascending", CanonicalFactComparer.Ascending, null),
            new("canonical order reversed", CanonicalFactComparer.Reversed, null),
        };

        for (var shuffleIndex = 0; shuffleIndex < 8; shuffleIndex++)
        {
            var seed = ShuffleDerivation.ShuffleSeed(scenarioName, shuffleIndex);
            var permutationIndices = ShuffleDerivation.FisherYatesPermutation(seed, canonical.Length);
            var shuffled = permutationIndices.Select(index => canonical[index]).ToArray();

            var position = new Dictionary<GroundFact, int>();
            for (var i = 0; i < shuffled.Length; i++)
            {
                position[shuffled[i]] = i;
            }

            var comparer = Comparer<GroundFact>.Create((a, b) =>
                PositionOf(position, a).CompareTo(PositionOf(position, b)));

            cases.Add(new OrderingCase($"shuffle {shuffleIndex}", comparer, shuffled));
        }

        return cases;
    }

    private static int PositionOf(Dictionary<GroundFact, int> position, GroundFact fact) =>
        position.TryGetValue(fact, out var index) ? index : int.MaxValue;

    /// <summary>
    /// Checks <paramref name="expected"/> against every case in <paramref name="cases"/>,
    /// measuring each via <paramref name="measure"/>. Returns the first mismatch as a failure
    /// message via <see cref="Xunit.Assert.Fail(string)"/>, or does nothing if every case agrees.
    /// Factored out from the real planner-driving loop in <see cref="ExpectationChecker"/> so the
    /// comparison-and-message logic is unit testable against fabricated per-ordering counts,
    /// without a real planner call.
    /// </summary>
    public static void CheckAllOrderings(
        string scenarioLabel, int expected, IReadOnlyList<OrderingCase> cases, Func<OrderingCase, int> measure)
    {
        var message = TryCheckAllOrderings(scenarioLabel, expected, cases, measure);
        if (message is not null)
        {
            Xunit.Assert.Fail(message);
        }
    }

    /// <summary>
    /// As <see cref="CheckAllOrderings"/>, but returns the failure message instead of asserting,
    /// so unit tests can inspect its content directly.
    /// </summary>
    public static string? TryCheckAllOrderings(
        string scenarioLabel, int expected, IReadOnlyList<OrderingCase> cases, Func<OrderingCase, int> measure)
    {
        foreach (var @case in cases)
        {
            var actual = measure(@case);
            if (actual != expected)
            {
                return BuildMismatchMessage(scenarioLabel, expected, @case.Label, actual, @case.Permutation);
            }
        }

        return null;
    }

    private static string BuildMismatchMessage(
        string scenarioLabel, int expected, string caseLabel, int actual, IReadOnlyList<GroundFact>? permutation)
    {
        var baseMessage =
            $"scenario '{scenarioLabel}': expected nodesExpanded {expected} under every ordering, "
            + $"but ordering '{caseLabel}' reported {actual}.";

        return permutation is null
            ? baseMessage
            : $"{baseMessage} permutation: [{string.Join(", ", permutation)}]";
    }
}