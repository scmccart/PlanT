using System.Collections.Concurrent;
using System.Linq;

using Planter.States;
using Planter.Storage;
using Planter.Terms;

using Xunit;

namespace Planter.Storage.Tests;

/// <summary>
/// The shared behavioral contract every <see cref="IStateStore"/> implementation must satisfy —
/// run here against <see cref="InMemoryStateStore"/> (see <see cref="InMemoryStateStoreContractTests"/>,
/// the contract's executable specification per design decision 6 in
/// openspec/changes/archive/2026-07-07-persistent-storage/design.md) and, unmodified, against every durable backend
/// (Epic 08 Task 3's file-system adapter). A concrete subclass supplies only
/// <see cref="CreateStoreAsync"/>; every test method here is identical across stores. In the
/// spirit of <c>Planter.Tests.States.StateConcurrencyTests</c>, the concurrency tests are
/// correctness smoke tests, not throughput benchmarks — counts are only large enough to make
/// interleaving bugs likely to surface.
/// </summary>
public abstract class StateStoreContractTests
{
    /// <summary>Creates a fresh store instance whose initial <see cref="IStateStore.Current"/> is <paramref name="initial"/>.</summary>
    protected abstract ValueTask<IStateStore> CreateStoreAsync(State initial);

    private static GroundFact At(string who, string where) => new("at", Constant.Of(who), Constant.Of(where));

    [Fact]
    public async Task ApplyAsync_RetractsAndAsserts_MatchesStateApplyAndPublishesToCurrent()
    {
        var initial = State.From([At("agent", "camp")]);
        await using var store = await CreateStoreAsync(initial);

        var result = await store.ApplyAsync(
            retractions: [At("agent", "camp")],
            assertions: [At("agent", "forest")],
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var expected = initial.Apply(deletes: [At("agent", "camp")], adds: [At("agent", "forest")]);
        Assert.Equal(expected, result.Value);
        Assert.Equal(expected, store.Current);
    }

    [Fact]
    public async Task ReplaceAsync_WithANewState_WhollyOverwritesCurrent()
    {
        var initial = State.From([At("agent", "camp")]);
        await using var store = await CreateStoreAsync(initial);
        var replacement = State.From([At("agent", "forest"), At("axe", "camp")]);

        var result = await store.ReplaceAsync(replacement, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(replacement, result.Value);
        Assert.Equal(replacement, store.Current);
    }

    [Fact]
    public async Task ApplyAsync_ManyConcurrentDisjointBatches_EveryBatchLandsNoneLost()
    {
        await using var store = await CreateStoreAsync(State.Empty);

        const int batchCount = 32;
        var cancellationToken = TestContext.Current.CancellationToken;
        var tasks = Enumerable.Range(0, batchCount)
            .Select(i => store.ApplyAsync(
                retractions: [],
                assertions: [new GroundFact("batch", Constant.Of((long)i))],
                cancellationToken).AsTask())
            .ToArray();

        var results = await Task.WhenAll(tasks);

        Assert.All(results, static result => Assert.True(result.IsSuccess));
        Assert.Equal(batchCount, store.Current.Count);
        for (var i = 0; i < batchCount; i++)
        {
            Assert.True(store.Current.Contains(new GroundFact("batch", Constant.Of((long)i))));
        }
    }

    [Fact]
    public async Task Current_ReadDuringAConcurrentWriter_AlwaysSeesACompleteSnapshot()
    {
        await using var store = await CreateStoreAsync(State.Empty);
        var failures = new ConcurrentQueue<string>();
        const int writerBatches = 40;
        var cancellationToken = TestContext.Current.CancellationToken;

        var writer = Task.Run(
            async () =>
            {
                for (var i = 0; i < writerBatches; i++)
                {
                    await store.ApplyAsync(retractions: [], assertions: [new GroundFact("seq", Constant.Of((long)i))], cancellationToken);
                }
            },
            cancellationToken);

        var reader = Task.Run(
            () =>
            {
                for (var i = 0; i < 1000; i++)
                {
                    // A reader holds this reference for the rest of the loop body; a concurrent
                    // writer publishing a new State can never mutate it out from under the
                    // reader, since State is immutable — the count of "seq" facts inside the
                    // snapshot must always equal the snapshot's own fact count (nothing else is
                    // ever added).
                    var snapshot = store.Current;
                    var seqCount = snapshot.Facts.Count(static fact => fact.Functor == "seq");
                    if (snapshot.Count != seqCount)
                    {
                        failures.Enqueue($"read {i}: snapshot count {snapshot.Count} != seq fact count {seqCount}");
                    }
                }
            },
            cancellationToken);

        await Task.WhenAll(writer, reader);

        Assert.Empty(failures);
        Assert.Equal(writerBatches, store.Current.Count);
    }

    // These two tests deliberately pass a pre-canceled token of their own, not
    // TestContext.Current.CancellationToken - the whole point is to exercise this store's own
    // cancellation contract (ADR-0002 decision rule 3), not the test host's cancellation.
#pragma warning disable xUnit1051
    [Fact]
    public async Task ApplyAsync_PreCanceledToken_ThrowsAndLeavesCurrentIntact()
    {
        var initial = State.From([At("agent", "camp")]);
        await using var store = await CreateStoreAsync(initial);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await store.ApplyAsync(retractions: [], assertions: [At("agent", "forest")], cts.Token));

        Assert.Equal(initial, store.Current);
    }

    [Fact]
    public async Task ReplaceAsync_PreCanceledToken_ThrowsAndLeavesCurrentIntact()
    {
        var initial = State.From([At("agent", "camp")]);
        await using var store = await CreateStoreAsync(initial);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await store.ReplaceAsync(State.From([At("agent", "forest")]), cts.Token));

        Assert.Equal(initial, store.Current);
    }
#pragma warning restore xUnit1051

    [Fact]
    public async Task ApplyAsync_NullRetractions_ThrowsArgumentNullException()
    {
        await using var store = await CreateStoreAsync(State.Empty);

        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await store.ApplyAsync(retractions: null!, assertions: [], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ApplyAsync_NullAssertions_ThrowsArgumentNullException()
    {
        await using var store = await CreateStoreAsync(State.Empty);

        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await store.ApplyAsync(retractions: [], assertions: null!, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ReplaceAsync_NullState_ThrowsArgumentNullException()
    {
        await using var store = await CreateStoreAsync(State.Empty);

        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await store.ReplaceAsync(null!, TestContext.Current.CancellationToken));
    }
}