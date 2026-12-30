using Planter.Terms;

using Xunit;

namespace Planter.ScenarioTests;

/// <summary>
/// Task 16, Task 2: unit tests for the <c>nodesExpanded</c> invariance-checking machinery
/// (<see cref="OrderingInvariance"/>'s companion file), independent of the real corpus and the
/// real planner:
///
/// - the shared shuffle derivation produces a fixed, hard-coded permutation — the same literal
///   vector <c>rust/crates/planter-planner/tests/corpus_ordering_invariance.rs</c> asserts, so the
///   shared derivation is checked, not assumed (corpus/FORMAT.md, "The eight shuffles are part of
///   the shared contract");
/// - a count differing under one ordering fails <see cref="NodesExpandedInvariance.TryCheckAllOrderings"/>,
///   naming that ordering in the message (corpus/FORMAT.md, "Ordering-sensitive pin rejected"),
///   and for a shuffle, the message also names the index and prints the permutation
///   (corpus/FORMAT.md, "A failing shuffle is reproducible in both languages").
/// </summary>
public class OrderingInvarianceTests
{
    /// <summary>
    /// The shared cross-language test vector: shuffle index 0 for a scenario named
    /// <c>"firewood-basic"</c> over 3 facts. Computed once from the constant-by-constant
    /// derivation in corpus/FORMAT.md and hard-coded here and in the Rust mirror — a change to
    /// either language's implementation that silently diverges from the shared derivation fails
    /// one of the two tests.
    /// </summary>
    [Fact]
    public void ShuffleDerivation_MatchesHardCodedVector_ForFirewoodBasicShuffle0()
    {
        var seed = ShuffleDerivation.ShuffleSeed("firewood-basic", 0);
        var permutation = ShuffleDerivation.FisherYatesPermutation(seed, 3);

        Assert.Equal(ExpectedFirewoodBasicShuffle0Permutation, permutation);
    }

    private static readonly int[] ExpectedFirewoodBasicShuffle0Permutation = [2, 0, 1];

    /// <summary>
    /// The exact <see cref="ulong"/> seed for <c>ShuffleSeed("firewood-basic", 0)</c>, plus a
    /// 16-element permutation from that seed — long enough that the xorshift64* output multiplier
    /// is actually pinned, unlike <see cref="ShuffleDerivation_MatchesHardCodedVector_ForFirewoodBasicShuffle0"/>'s
    /// 3-element case: at <c>n = 3</c> the draw is reduced mod 3, and several wrong multipliers
    /// (including a one-bit-flipped <c>0x2545F4914F6CDD1E</c>, and even the golden-ratio constant
    /// itself) alias to the same <c>[2, 0, 1]</c> by coincidence. Both the seed and the 16-element
    /// vector were derived independently in Python from corpus/FORMAT.md's prose before writing
    /// this assertion.
    /// </summary>
    [Fact]
    public void ShuffleDerivation_MatchesHardCodedSeedAnd16ElementPermutation_ForFirewoodBasicShuffle0()
    {
        var seed = ShuffleDerivation.ShuffleSeed("firewood-basic", 0);
        Assert.Equal(0x7e715cafe1275e26UL, seed);

        var permutation = ShuffleDerivation.FisherYatesPermutation(seed, 16);
        Assert.Equal(ExpectedFirewoodBasicShuffle0Permutation16, permutation);
    }

    private static readonly int[] ExpectedFirewoodBasicShuffle0Permutation16 =
        [4, 9, 8, 7, 15, 11, 14, 6, 13, 3, 1, 5, 0, 2, 12, 10];

    /// <summary>
    /// The zero-seed replacement rule (corpus/FORMAT.md: xorshift64* has 0 as a fixed point): a
    /// raw seed of 0 is replaced by the golden-ratio constant <c>0x9E3779B97F4A7C15</c>, and the
    /// resulting 16-element permutation is the identical literal vector asserted in the Rust
    /// mirror.
    /// </summary>
    [Fact]
    public void ReplaceZeroSeed_ReplacesARawZeroSeed_AndProducesHardCodedPermutation()
    {
        var seed = ShuffleDerivation.ReplaceZeroSeed(0);
        Assert.Equal(0x9E3779B97F4A7C15UL, seed);

        var permutation = ShuffleDerivation.FisherYatesPermutation(seed, 16);
        Assert.Equal(ExpectedGoldenGammaSeedPermutation16, permutation);
    }

    private static readonly int[] ExpectedGoldenGammaSeedPermutation16 =
        [3, 8, 14, 6, 1, 15, 12, 4, 9, 11, 7, 5, 13, 0, 2, 10];

    [Fact]
    public void CountDifferingUnderAFixedOrdering_FailsNamingThatOrdering()
    {
        var facts = new[] { Fact("a"), Fact("b"), Fact("c") };
        var cases = NodesExpandedInvariance.BuildCases(facts, "count-differs-under-reversed");

        var message = NodesExpandedInvariance.TryCheckAllOrderings(
            "my-scenario", 5, cases, @case => @case.Label == "canonical order reversed" ? 6 : 5);

        Assert.NotNull(message);
        Assert.Contains("canonical order reversed", message, StringComparison.Ordinal);
        Assert.Contains("5", message, StringComparison.Ordinal);
        Assert.Contains("6", message, StringComparison.Ordinal);
    }

    [Fact]
    public void CountDifferingUnderAShuffle_NamesTheIndexAndPrintsThePermutation()
    {
        var facts = new[] { Fact("a"), Fact("b"), Fact("c") };
        var cases = NodesExpandedInvariance.BuildCases(facts, "count-differs-under-shuffle-3");

        var message = NodesExpandedInvariance.TryCheckAllOrderings(
            "my-scenario", 5, cases, @case => @case.Label == "shuffle 3" ? 9 : 5);

        Assert.NotNull(message);
        Assert.Contains("shuffle 3", message, StringComparison.Ordinal);
        Assert.Contains("permutation:", message, StringComparison.Ordinal);
    }

    private static GroundFact Fact(string functor) => new(functor);
}