using Planter.States;
using Planter.Storage;
using Planter.Storage.Files;

using Xunit;

namespace Planter.Storage.Tests;

/// <summary>
/// Instantiates <see cref="StateStoreContractTests"/> against <see cref="FileStateStore"/> — the
/// shared contract suite runs unmodified against the durable file-system adapter, exactly as it
/// does against <c>InMemoryStateStore</c> (design decision 6,
/// openspec/changes/archive/2026-07-07-persistent-storage/design.md). Each test instance gets its own temporary
/// directory, removed afterward via <see cref="IAsyncLifetime"/>.
/// </summary>
public sealed class FileStateStoreContractTests : StateStoreContractTests, IAsyncLifetime
{
    private string _directory = string.Empty;

    /// <inheritdoc/>
    public ValueTask InitializeAsync()
    {
        _directory = Directory.CreateTempSubdirectory("planter-storage-contract-").FullName;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask DisposeAsync()
    {
        Directory.Delete(_directory, recursive: true);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    protected override async ValueTask<IStateStore> CreateStoreAsync(State initial)
    {
        var path = Path.Combine(_directory, $"{Guid.NewGuid():N}.json");

        var opened = await FileStateStore.OpenAsync(path);
        Assert.True(opened.IsSuccess);

        var replaced = await opened.Value.ReplaceAsync(initial);
        Assert.True(replaced.IsSuccess);

        return opened.Value;
    }
}