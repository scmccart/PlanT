using System.Collections.Concurrent;

using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Unification;

public class RenamingTests
{
    [Fact]
    public void Rename_SameVariableAppliedTwice_ReturnsTheSameFreshVariable()
    {
        var renaming = Renaming.CreateFresh();
        var tree = new Variable("tree");

        var first = renaming.Rename(tree);
        var second = renaming.Rename(tree);

        Assert.Equal(first, second);
        Assert.NotEqual(tree, first);
        Assert.Equal("tree", first.Name);
        Assert.NotEqual(0, first.Generation);
    }

    [Fact]
    public void Apply_AcrossMultipleFacts_MapsSharedVariableToTheSameFreshVariableEverywhere()
    {
        var renaming = Renaming.CreateFresh();
        var tree = new Variable("tree");
        var who = new Variable("who");
        var mature = new Fact("mature", tree);
        var holds = new Fact("holds", who, tree);

        var renamedMature = renaming.Apply(mature);
        var renamedHolds = renaming.Apply(holds);

        // ?tree's fresh copy in the first fact must be the exact same variable as in the second.
        Assert.Equal(renamedMature.Arguments[0], renamedHolds.Arguments[1]);
        Assert.NotEqual(tree, renamedMature.Arguments[0]);
        Assert.NotEqual(who, renamedHolds.Arguments[0]);
    }

    [Fact]
    public void Apply_OnConstantArgument_ReturnsTheSameInstance()
    {
        var renaming = Renaming.CreateFresh();
        var agent = Constant.Of("agent");
        var place = new Variable("place");
        var fact = new Fact("at", agent, place);

        var applied = renaming.Apply(fact);

        Assert.Same(agent, applied.Arguments[0]);
        Assert.NotSame(place, applied.Arguments[1]);
    }

    [Fact]
    public void Apply_OnGroundFact_ReturnsTheSameInstance()
    {
        var ground = new GroundFact("mature", Constant.Of("oak3"));

        var applied = Renaming.CreateFresh().Apply(ground);

        Assert.Same(ground, applied);
    }

    [Fact]
    public void Apply_OnGroundArgumentsFact_ReturnsTheSameInstance()
    {
        var fact = new Fact("mature", Constant.Of("oak3"));

        var applied = Renaming.CreateFresh().Apply(fact);

        Assert.Same(fact, applied);
    }

    [Fact]
    public void TwoInstances_RenamingTheSamePattern_ShareNoVariables()
    {
        var tree = new Variable("tree");
        var pattern = new Fact("mature", tree);

        var copyA = Renaming.CreateFresh().Apply(pattern);
        var copyB = Renaming.CreateFresh().Apply(pattern);

        Assert.NotEqual(copyA, copyB);
        Assert.NotEqual(copyA.Arguments[0], copyB.Arguments[0]);
        // Standardize-apart holds under unification too: copy A's variable binds nothing in copy B.
        var boundOnA = Unifier.Unify(copyA, new Fact("mature", Constant.Of("oak3")), Substitution.Empty);
        Assert.NotNull(boundOnA);
        Assert.False(boundOnA!.TryGetBinding((Variable)copyB.Arguments[0], out _));
    }

    [Fact]
    public void Rename_OnAnAlreadyGeneratedVariable_ReplacesGenerationRatherThanStacking()
    {
        // Mint the input through a real Renaming rather than fabricating a generation: the
        // process-wide counter never repeats, so re-renaming its output can never collide,
        // regardless of what the counter's current value happens to be.
        var tree = new Variable("tree");
        var firstGeneration = Renaming.CreateFresh().Rename(tree);

        var reRenamed = Renaming.CreateFresh().Rename(firstGeneration);

        Assert.Equal("tree", reRenamed.Name);
        Assert.NotEqual(firstGeneration.Generation, reRenamed.Generation);
        Assert.Matches(@"^\?tree#\d+$", reRenamed.ToString());
    }

    [Fact]
    public void Rename_OnAVariableWithAnUnreachableGeneration_StillReplacesRatherThanStacks()
    {
        // Constructed via the internal ctor (InternalsVisibleTo) with a generation the
        // process-wide counter cannot plausibly reach in a test run, unlike a small hardcoded
        // constant, which the counter legitimately reached on CI and made this case flaky.
        var alreadyGenerated = new Variable("tree", int.MaxValue);

        var renamed = Renaming.CreateFresh().Rename(alreadyGenerated);

        Assert.Equal("tree", renamed.Name);
        Assert.NotEqual(int.MaxValue, renamed.Generation);
        Assert.Matches(@"^\?tree#\d+$", renamed.ToString());
    }

    [Fact]
    public void Concurrency_ManyThreadsRenamingManyVariables_YieldPairwiseDistinctFreshVariables()
    {
        const int threadCount = 8;
        const int renamingsPerThread = 500;
        var seen = new ConcurrentDictionary<(string Name, int Generation), byte>();

        Parallel.For(0, threadCount, threadIndex =>
        {
            for (var i = 0; i < renamingsPerThread; i++)
            {
                var renaming = Renaming.CreateFresh();
                var fresh = renaming.Rename(new Variable($"v{threadIndex}_{i}"));

                Assert.True(seen.TryAdd((fresh.Name, fresh.Generation), 0));
            }
        });

        Assert.Equal(threadCount * renamingsPerThread, seen.Count);
    }
}