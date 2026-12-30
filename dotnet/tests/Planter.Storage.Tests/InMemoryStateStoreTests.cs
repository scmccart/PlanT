using Planter.States;
using Planter.Storage;
using Planter.Terms;

using Xunit;

namespace Planter.Storage.Tests;

/// <summary>
/// Behavior specific to <see cref="InMemoryStateStore"/> that the shared contract suite
/// (<see cref="StateStoreContractTests"/>) does not assert because it is not universal across
/// every <see cref="IStateStore"/> backend: synchronous completion and use-after-dispose.
/// </summary>
public class InMemoryStateStoreTests
{
    private static GroundFact At(string who, string where) => new("at", Constant.Of(who), Constant.Of(where));

    [Fact]
    public async Task Constructor_NoInitialState_DefaultsToEmpty()
    {
        await using var store = new InMemoryStateStore();

        Assert.Equal(State.Empty, store.Current);
    }

    [Fact]
    public async Task Constructor_WithInitialState_PublishesItAsCurrent()
    {
        var initial = State.From([At("agent", "camp")]);
        await using var store = new InMemoryStateStore(initial);

        Assert.Equal(initial, store.Current);
    }

    [Fact]
    public async Task ApplyAsync_Called_CompletesSynchronously()
    {
        await using var store = new InMemoryStateStore();

        var task = store.ApplyAsync(retractions: [], assertions: [At("agent", "camp")], TestContext.Current.CancellationToken);

        Assert.True(task.IsCompleted);
        await task;
    }

    [Fact]
    public async Task ReplaceAsync_Called_CompletesSynchronously()
    {
        await using var store = new InMemoryStateStore();

        var task = store.ReplaceAsync(State.From([At("agent", "camp")]), TestContext.Current.CancellationToken);

        Assert.True(task.IsCompleted);
        await task;
    }

    [Fact]
    public async Task DisposeAsync_ThenCurrent_ThrowsObjectDisposedException()
    {
        var store = new InMemoryStateStore();
        await store.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => store.Current);
    }

    [Fact]
    public async Task DisposeAsync_ThenApplyAsync_ThrowsObjectDisposedException()
    {
        var store = new InMemoryStateStore();
        await store.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await store.ApplyAsync(retractions: [], assertions: [At("agent", "camp")], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task DisposeAsync_ThenReplaceAsync_ThrowsObjectDisposedException()
    {
        var store = new InMemoryStateStore();
        await store.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await store.ReplaceAsync(State.Empty, TestContext.Current.CancellationToken));
    }
}