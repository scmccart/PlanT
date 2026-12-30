using System.Collections.Concurrent;

using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.States;

/// <summary>
/// Documents the design's share-without-locking guarantee (design decision 1: "Thread safety is by
/// construction: no mutation exists to lock against"). Many threads query and derive from the SAME
/// shared <see cref="State"/> instance concurrently, with no external synchronization, and every
/// thread must see exactly the expected results on every round while the shared instance stays
/// byte-for-byte unchanged. This is a correctness smoke test, not a stress/perf benchmark (Epic 09
/// owns that) — the thread and iteration counts are only large enough to make lock-free interference
/// likely to surface, not to push throughput.
/// </summary>
public class StateConcurrencyTests
{
    private static GroundFact Mature(string tree) => new("mature", Constant.Of(tree));

    private static GroundFact Log(string tree) => new("log", Constant.Of(tree));

    private static GroundFact Felled(string tree) => new("felled", Constant.Of(tree));

    private static readonly GroundFact AxeAvailable = new("axeAvailable");

    private static readonly GroundFact At = new("at", Constant.Of("agent"), Constant.Of("camp"));

    private static readonly string[] MatureTrees = ["oak1", "oak2", "oak3", "birch1", "birch2"];

    private static readonly string[] LogTrees = ["cedar1", "cedar2", "cedar3"];

    private static State BuildSharedState() =>
        State.From([.. MatureTrees.Select(Mature), .. LogTrees.Select(Log), AxeAvailable, At]);

    [Fact]
    public void ManyThreads_QueryAndDeriveFromASharedState_ProduceConsistentResults()
    {
        var shared = BuildSharedState();
        var originalCount = shared.Count;
        var failures = new ConcurrentQueue<string>();

        const int threadCount = 16;
        const int iterationsPerThread = 50;

        Parallel.For(
            0,
            threadCount,
            new ParallelOptions { MaxDegreeOfParallelism = threadCount },
            threadIndex =>
            {
                for (var iteration = 0; iteration < iterationsPerThread; iteration++)
                {
                    RunOneRound(shared, threadIndex, iteration, failures);
                }
            });

        Assert.Empty(failures);

        // The shared instance must be exactly as built, after every thread has hammered it: this is
        // the guarantee under test, restated as an assertion on the instance itself rather than on
        // what any one thread observed.
        Assert.Equal(originalCount, shared.Count);
        Assert.True(shared.Equals(BuildSharedState()));
    }

    private static void RunOneRound(State shared, int threadIndex, int iteration, ConcurrentQueue<string> failures)
    {
        var label = $"thread {threadIndex} iteration {iteration}";

        // (a) Query the shared state; the expected match/membership result is known exactly.
        var tree = new Variable("tree");
        var matureMatches = shared.Match(new Fact("mature", tree), Substitution.Empty).ToList();
        if (matureMatches.Count != MatureTrees.Length)
        {
            failures.Enqueue($"{label}: expected {MatureTrees.Length} mature matches, got {matureMatches.Count}");
        }

        foreach (var expected in MatureTrees)
        {
            if (!matureMatches.Any(m => m.Fact.Equals(Mature(expected)) && m.Bindings.Walk(tree).Equals(Constant.Of(expected))))
            {
                failures.Enqueue($"{label}: missing or mis-bound mature match for {expected}");
            }
        }

        if (!shared.Contains(AxeAvailable) || !shared.Match(AxeAvailable, Substitution.Empty).Any())
        {
            failures.Enqueue($"{label}: axeAvailable ground query unexpectedly failed");
        }

        var ghost = Felled($"ghost{threadIndex}-{iteration}");
        if (shared.Contains(ghost) || shared.Match(ghost, Substitution.Empty).Any())
        {
            failures.Enqueue($"{label}: absent ground fact unexpectedly present");
        }

        // (b) Derive private variants via Add/Remove/Apply; verify their contents in isolation.
        var derived = shared
            .Add(ghost)
            .Remove(Log(LogTrees[0]))
            .Apply(deletes: [Mature(MatureTrees[0])], adds: [Log("newlyFelled")]);

        if (!derived.Contains(ghost))
        {
            failures.Enqueue($"{label}: derived state missing the fact added via Add");
        }

        if (derived.Contains(Log(LogTrees[0])))
        {
            failures.Enqueue($"{label}: derived state still contains the fact removed via Remove");
        }

        if (derived.Contains(Mature(MatureTrees[0])))
        {
            failures.Enqueue($"{label}: derived state still contains the fact deleted via Apply");
        }

        if (!derived.Contains(Log("newlyFelled")))
        {
            failures.Enqueue($"{label}: derived state missing the fact added via Apply");
        }

        var expectedDerivedCount = MatureTrees.Length + LogTrees.Length + 2 /* AxeAvailable, At */
            + 1 /* Add(ghost) */ - 1 /* Remove */ - 1 /* Apply delete */ + 1 /* Apply add */;
        if (derived.Count != expectedDerivedCount)
        {
            failures.Enqueue($"{label}: derived state count {derived.Count}, expected {expectedDerivedCount}");
        }

        // (c) The shared instance this round started from must show none of the above derivations.
        if (shared.Contains(ghost))
        {
            failures.Enqueue($"{label}: shared state leaked the fact only Add put on the derived variant");
        }

        if (!shared.Contains(Log(LogTrees[0])))
        {
            failures.Enqueue($"{label}: shared state lost a fact that only the derived variant removed");
        }

        if (!shared.Contains(Mature(MatureTrees[0])))
        {
            failures.Enqueue($"{label}: shared state lost a fact that only the derived variant deleted via Apply");
        }

        if (shared.Contains(Log("newlyFelled")))
        {
            failures.Enqueue($"{label}: shared state gained a fact that only the derived variant added via Apply");
        }

        if (shared.Count != MatureTrees.Length + LogTrees.Length + 2)
        {
            failures.Enqueue($"{label}: shared state fact count drifted to {shared.Count}");
        }
    }
}