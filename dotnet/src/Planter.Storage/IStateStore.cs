using System.Threading;
using System.Threading.Tasks;

using Planter.States;
using Planter.Terms;

namespace Planter.Storage;

/// <summary>
/// The storage backend contract: a synchronous snapshot read plus an atomic, async batch update.
/// Implementations range from the zero-IO <see cref="InMemoryStateStore"/> to durable
/// file/database backends (the file store in <c>Planter.Storage.Files</c>); a host implementing a custom backend needs only
/// this port package, never a specific adapter.
/// </summary>
/// <remarks>
/// <para>
/// <b>Snapshot reads never block.</b> <see cref="Current"/> is the immutable <see cref="State"/>
/// this store last committed. Because <see cref="State"/> is already an immutable value,
/// observing a consistent snapshot while a write is in flight costs one reference read — there is
/// nothing to lock and nothing to await on the read path (design decision 1,
/// openspec/changes/archive/2026-07-07-persistent-storage/design.md).
/// </para>
/// <para>
/// <b>Writes are async from the start.</b> <see cref="ApplyAsync"/> and <see cref="ReplaceAsync"/>
/// return <see cref="ValueTask{TResult}"/> so database/server backends fit the contract without a
/// v2; <see cref="InMemoryStateStore"/> completes synchronously, so callers on a hot path (game
/// loops) pay no async tax.
/// </para>
/// <para>
/// <b>Single writer per store instance.</b> Concurrent callers are serialized into sequential
/// batches — never interleaved or lost (design decision 6). Multi-writer coordination across
/// processes is out of scope; a host needing that brings its own backend.
/// </para>
/// <para>
/// <b>Cancellation throws, per ADR-0002 decision rule 3.</b> A store write is host-initiated IO,
/// not a bounded search, so a canceled <see cref="CancellationToken"/> surfaces as
/// <see cref="OperationCanceledException"/> — the opposite of the planner's <c>Cancelled</c>
/// failure value (docs/adr/0002-bounded-search-exits-are-failure-values.md). Cancellation is
/// observed only before the write's commit point; once a batch begins committing it always lands
/// complete, so a canceled write can never tear the state.
/// </para>
/// </remarks>
public interface IStateStore : IAsyncDisposable
{
    /// <summary>
    /// The most recently committed state, as a consistent, immutable snapshot. Synchronous and
    /// non-blocking: it never waits behind a concurrent <see cref="ApplyAsync"/> or
    /// <see cref="ReplaceAsync"/> call.
    /// </summary>
    State Current { get; }

    /// <summary>
    /// Atomically replaces the current state with <c>(Current − retractions) &#8746; assertions</c>
    /// (see <see cref="State.Apply"/>), durably commits it, then publishes it as the new
    /// <see cref="Current"/>. Concurrent callers are serialized: batches apply one at a time, each
    /// against the state the previous one committed.
    /// </summary>
    /// <param name="retractions">The facts to remove, applied before <paramref name="assertions"/>.</param>
    /// <param name="assertions">The facts to add, applied after <paramref name="retractions"/>.</param>
    /// <param name="cancellationToken">
    /// Observed only before the commit point (see the type remarks); a canceled token throws
    /// <see cref="OperationCanceledException"/> and leaves <see cref="Current"/> unchanged.
    /// </param>
    /// <returns>
    /// A successful result carrying the newly committed state, or a failure result carrying a
    /// <see cref="StorageError"/> (for example <see cref="StorageErrorKind.IoFailure"/> from a
    /// durable backend).
    /// </returns>
    ValueTask<Result<State, StorageError>> ApplyAsync(
        IEnumerable<GroundFact> retractions,
        IEnumerable<GroundFact> assertions,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Wholesale-overwrites the current state with <paramref name="state"/> (initial load,
    /// host-side rebuild), durably commits it, then publishes it as the new <see cref="Current"/>.
    /// Concurrent callers are serialized, as with <see cref="ApplyAsync"/>.
    /// </summary>
    /// <param name="state">The state to become the new <see cref="Current"/>.</param>
    /// <param name="cancellationToken">
    /// Observed only before the commit point (see the type remarks); a canceled token throws
    /// <see cref="OperationCanceledException"/> and leaves <see cref="Current"/> unchanged.
    /// </param>
    /// <returns>
    /// A successful result carrying <paramref name="state"/>, or a failure result carrying a
    /// <see cref="StorageError"/> from a durable backend.
    /// </returns>
    ValueTask<Result<State, StorageError>> ReplaceAsync(
        State state, CancellationToken cancellationToken = default);
}