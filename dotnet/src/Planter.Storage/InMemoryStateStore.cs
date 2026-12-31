using System.Threading;
using System.Threading.Tasks;

using Planter.States;
using Planter.Terms;

namespace Planter.Storage;

/// <summary>
/// The zero-IO, in-process reference implementation of <see cref="IStateStore"/>: an ephemeral
/// store for hosts that need the contract's semantics (atomic batches, single-writer
/// serialization, non-blocking snapshot reads) without persistence. Also the contract's
/// executable specification (design decision 6,
/// openspec/changes/archive/2026-07-07-persistent-storage/design.md) — the shared contract test suite
/// (<c>StateStoreContractTests</c>) runs against this store first, and again, unmodified, against
/// every durable backend.
/// </summary>
/// <remarks>
/// A single <see cref="Lock"/> object serializes writers (design decision 6's "Interlocked/lock"
/// semantics); the published <see cref="Current"/> reference is read and written through
/// <see cref="Volatile"/> so a reader never observes a torn or stale reference without needing to
/// take that lock itself — <see cref="State"/> is already an immutable value, so publishing a new
/// one is a single reference swap.
/// </remarks>
public sealed class InMemoryStateStore : IStateStore
{
    private readonly Lock _writeLock = new();
    private State _current;
    private volatile bool _disposed;

    /// <summary>
    /// Creates a store whose initial <see cref="Current"/> is <paramref name="initial"/>, or
    /// <see cref="State.Empty"/> when omitted.
    /// </summary>
    /// <param name="initial">The initial state; defaults to <see cref="State.Empty"/>.</param>
    public InMemoryStateStore(State? initial = null)
    {
        _current = initial ?? State.Empty;
    }

    /// <inheritdoc/>
    /// <exception cref="ObjectDisposedException">This store has been disposed.</exception>
    public State Current
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return Volatile.Read(ref _current);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="retractions"/> or <paramref name="assertions"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ObjectDisposedException">This store has been disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled before the commit point.</exception>
    public ValueTask<Result<State, StorageError>> ApplyAsync(
        IEnumerable<GroundFact> retractions,
        IEnumerable<GroundFact> assertions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(retractions);
        ArgumentNullException.ThrowIfNull(assertions);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_writeLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();

            var updated = Volatile.Read(ref _current).Apply(retractions, assertions);
            Volatile.Write(ref _current, updated);
            return new ValueTask<Result<State, StorageError>>(Result.Success<State, StorageError>(updated));
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">This store has been disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled before the commit point.</exception>
    public ValueTask<Result<State, StorageError>> ReplaceAsync(
        State state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_writeLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();

            Volatile.Write(ref _current, state);
            return new ValueTask<Result<State, StorageError>>(Result.Success<State, StorageError>(state));
        }
    }

    /// <summary>
    /// Marks this store disposed; every subsequent call to <see cref="Current"/>,
    /// <see cref="ApplyAsync"/>, or <see cref="ReplaceAsync"/> throws
    /// <see cref="ObjectDisposedException"/>. A no-op beyond that flag: this store holds no OS
    /// resources to release. <see cref="IAsyncDisposable"/> is still the right shape here — it is
    /// part of the <see cref="IStateStore"/> contract every implementation shares, including
    /// durable backends (such as the file store) that do hold resources such as open file handles and OS
    /// locks.
    /// </summary>
    public ValueTask DisposeAsync()
    {
        _disposed = true;
        return ValueTask.CompletedTask;
    }
}