using Planter.States;
using Planter.Storage;

namespace Planter.Storage.Tests;

/// <summary>
/// Instantiates <see cref="StateStoreContractTests"/> against <see cref="InMemoryStateStore"/> —
/// the contract's executable specification (design decision 6,
/// openspec/changes/archive/2026-07-07-persistent-storage/design.md).
/// </summary>
public sealed class InMemoryStateStoreContractTests : StateStoreContractTests
{
    /// <inheritdoc/>
    protected override ValueTask<IStateStore> CreateStoreAsync(State initial) =>
        ValueTask.FromResult<IStateStore>(new InMemoryStateStore(initial));
}