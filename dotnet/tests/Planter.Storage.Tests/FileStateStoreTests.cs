using Planter.States;
using Planter.Storage;
using Planter.Storage.Files;
using Planter.Terms;

using Xunit;

namespace Planter.Storage.Tests;

/// <summary>
/// Behavior specific to <see cref="FileStateStore"/> that the shared contract suite
/// (<see cref="StateStoreContractTests"/>) does not assert because it is not universal across
/// every <see cref="IStateStore"/> backend: durable initialization, cross-process lock
/// enforcement, corrupt/future-version file handling, crash-consistency (the kill-point
/// simulation via the internal test seam), and flush-before-replace ordering.
/// </summary>
public sealed class FileStateStoreTests : IAsyncLifetime
{
    private string _directory = string.Empty;

    /// <inheritdoc/>
    public ValueTask InitializeAsync()
    {
        _directory = Directory.CreateTempSubdirectory("planter-filestore-tests-").FullName;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        Directory.Delete(_directory, recursive: true);
        return ValueTask.CompletedTask;
    }

    private string NewPath() => Path.Combine(_directory, $"{Guid.NewGuid():N}.json");

    private static GroundFact At(string who, string where) => new("at", Constant.Of(who), Constant.Of(where));

    [Fact]
    public async Task OpenAsync_FreshPath_InitializesEmptyAndWritesADurableFile()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;

        var result = await FileStateStore.OpenAsync(path, cancellationToken);
        Assert.True(result.IsSuccess);
        await using var store = result.Value;

        Assert.Equal(State.Empty, store.Current);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task OpenAsync_ExistingValidFile_LoadsTheExactState()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;
        var expected = State.From([At("agent", "camp"), At("axe", "camp")]);

        await using (var writer = (await FileStateStore.OpenAsync(path, cancellationToken)).Value)
        {
            var replaced = await writer.ReplaceAsync(expected, cancellationToken);
            Assert.True(replaced.IsSuccess);
        }

        var reopened = await FileStateStore.OpenAsync(path, cancellationToken);
        Assert.True(reopened.IsSuccess);
        await using var store = reopened.Value;

        Assert.Equal(expected, store.Current);
    }

    [Fact]
    public async Task OpenAsync_CorruptFile_SurfacesTheExactValidationErrorKind()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(path, "{ not json", cancellationToken);

        var result = await FileStateStore.OpenAsync(path, cancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.MalformedDocument, result.Error.Kind);
    }

    [Fact]
    public async Task OpenAsync_VersionTwoFile_ReturnsUnsupportedFormatVersion()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(
            path,
            """{ "format": "plant-state", "version": 2, "facts": [] }""",
            cancellationToken);

        var result = await FileStateStore.OpenAsync(path, cancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(StorageErrorKind.UnsupportedFormatVersion, result.Error.Kind);
    }

    [Fact]
    public async Task ApplyAsync_ThenDisposeThenReopen_PersistsAcrossStoreLifetimes()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;

        await using (var store = (await FileStateStore.OpenAsync(path, cancellationToken)).Value)
        {
            await store.ApplyAsync(retractions: [], assertions: [At("agent", "camp")], cancellationToken);
            await store.ApplyAsync(retractions: [], assertions: [At("axe", "camp")], cancellationToken);
        }

        var reopened = await FileStateStore.OpenAsync(path, cancellationToken);
        Assert.True(reopened.IsSuccess);
        await using var reopenedStore = reopened.Value;

        Assert.Equal(State.From([At("agent", "camp"), At("axe", "camp")]), reopenedStore.Current);
    }

    [Fact]
    public async Task OpenAsync_SecondCallWhileLocked_ReturnsIoFailureNamingTheConflict()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var first = (await FileStateStore.OpenAsync(path, cancellationToken)).Value;

        var second = await FileStateStore.OpenAsync(path, cancellationToken);

        Assert.False(second.IsSuccess);
        Assert.Equal(StorageErrorKind.IoFailure, second.Error.Kind);
        Assert.Contains(path, second.Error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAsync_AfterThePriorStoreIsDisposed_SucceedsBecauseTheLockWasReleased()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;

        var first = (await FileStateStore.OpenAsync(path, cancellationToken)).Value;
        await first.DisposeAsync();

        var second = await FileStateStore.OpenAsync(path, cancellationToken);

        Assert.True(second.IsSuccess);
        await second.Value.DisposeAsync();
    }

    // The kill-point simulation: the interceptor throws an IOException immediately before the
    // atomic File.Move that would promote the temp file onto the real one. That is the closest
    // in-process approximation of a real process crash at that exact point - the write path's own
    // IoFailure catch is what turns the injected exception into a Result, so the assertion that
    // matters is not the returned Result's shape but what is left durably on disk: the OLD state,
    // untouched, because the promote itself never ran.
    [Fact]
    public async Task ApplyAsync_InterceptorThrowsBeforeReplace_LeavesTheOldStateOnDiskAndTheNextOpenCleansTheStaleTmp()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;
        var interceptor = new RecordingInterceptor();

        var opened = await FileStateStore.OpenAsync(path, interceptor, cancellationToken);
        Assert.True(opened.IsSuccess);
        var store = opened.Value;

        var firstApply = await store.ApplyAsync(retractions: [], assertions: [At("agent", "camp")], cancellationToken);
        Assert.True(firstApply.IsSuccess);

        interceptor.ThrowOnBeforeReplace = true;
        var killed = await store.ApplyAsync(retractions: [], assertions: [At("axe", "camp")], cancellationToken);

        Assert.False(killed.IsSuccess);
        Assert.Equal(StorageErrorKind.IoFailure, killed.Error.Kind);
        // The interrupted commit never reached the point that publishes Current, so even this
        // still-open instance reports the pre-crash state.
        Assert.Equal(State.From([At("agent", "camp")]), store.Current);

        await store.DisposeAsync();

        var tmpPath = path + ".tmp";
        Assert.True(File.Exists(tmpPath));

        var reopened = await FileStateStore.OpenAsync(path, cancellationToken);
        Assert.True(reopened.IsSuccess);
        await using var reopenedStore = reopened.Value;

        Assert.Equal(State.From([At("agent", "camp")]), reopenedStore.Current);
        Assert.False(File.Exists(tmpPath));
    }

    [Fact]
    public async Task ApplyAsync_ObservesFlushBeforeReplaceThroughTheInterceptor()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;
        var interceptor = new RecordingInterceptor();

        var opened = await FileStateStore.OpenAsync(path, interceptor, cancellationToken);
        Assert.True(opened.IsSuccess);
        await using var store = opened.Value;
        interceptor.Stages.Clear();

        var result = await store.ApplyAsync(retractions: [], assertions: [At("agent", "camp")], cancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(["AfterTempWritten", "AfterFlush", "BeforeReplace"], interceptor.Stages);
    }

    // Deliberately passes a pre-canceled token of its own rather than TestContext's, to exercise
    // this store's own cancellation contract (ADR-0002 decision rule 3) rather than the test
    // host's cancellation.
#pragma warning disable xUnit1051
    [Fact]
    public async Task ApplyAsync_PreCanceledToken_ThrowsAndLeavesTheFileUnchanged()
    {
        var path = NewPath();
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var store = (await FileStateStore.OpenAsync(path, cancellationToken)).Value;
        await store.ApplyAsync(retractions: [], assertions: [At("agent", "camp")], cancellationToken);
        var beforeCancel = await File.ReadAllTextAsync(path, cancellationToken);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            await store.ApplyAsync(retractions: [], assertions: [At("axe", "camp")], cts.Token));

        var afterCancel = await File.ReadAllTextAsync(path, cancellationToken);
        Assert.Equal(beforeCancel, afterCancel);
        Assert.Equal(State.From([At("agent", "camp")]), store.Current);
    }
#pragma warning restore xUnit1051
}