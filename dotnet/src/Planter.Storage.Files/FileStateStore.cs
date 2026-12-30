using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Planter.States;
using Planter.Storage;
using Planter.Terms;

namespace Planter.Storage.Files;

/// <summary>
/// The file-system adapter: a single-file, durable <see cref="IStateStore"/> with atomic batch
/// updates and single-writer enforcement across processes. This is Planter's only storage project
/// that touches <see cref="System.IO"/> — the port package (<c>Planter.Storage</c>, including
/// <c>StateSerializer</c> and <c>InMemoryStateStore</c>) stays IO-free (ADR-0003).
/// </summary>
/// <remarks>
/// <para>
/// <b>Atomicity (design decision 4, openspec/changes/archive/2026-07-07-persistent-storage/design.md).</b> Every
/// commit serializes the new state to <c>{path}.tmp</c>, forces it to disk
/// (<see cref="System.IO.FileStream.Flush(bool)"/> with <c>flushToDisk: true</c>), then promotes
/// it onto <c>{path}</c> with <see cref="System.IO.File.Move(string, string, bool)"/> using
/// <c>overwrite: true</c>. <see cref="System.IO.File.Move(string, string, bool)"/> was chosen over
/// <see cref="System.IO.File.Replace(string, string, string?)"/> for the atomic promote because
/// <c>Replace</c> requires the destination to already exist (it throws when it does not), which
/// would fail the very first commit of a brand-new store; <c>Move</c> with <c>overwrite: true</c>
/// is atomic on both Windows (<c>MoveFileEx</c> with <c>MOVEFILE_REPLACE_EXISTING</c>, same-volume
/// rename) and POSIX platforms (<c>rename(2)</c>), so it gives the same all-or-nothing guarantee
/// without the existing-destination restriction. Only after the promote succeeds does
/// <see cref="Current"/> observe the new state, so a crash at any point before or during the
/// promote leaves either the previous complete file or the new complete file on disk, never a
/// torn one; a leftover <c>.tmp</c> found on <see cref="OpenAsync(string, CancellationToken)"/> is therefore stale by
/// construction and is deleted.
/// </para>
/// <para>
/// <b>Single writer, enforced (design decision 6).</b> <see cref="OpenAsync(string, CancellationToken)"/> takes an exclusive
/// OS lock on a <c>{path}.lock</c> sibling for the store's lifetime (hence
/// <see cref="IAsyncDisposable"/>); a second <see cref="OpenAsync(string, CancellationToken)"/> on the same path fails with
/// <see cref="StorageErrorKind.IoFailure"/> naming the conflict. Within one store instance,
/// concurrent <see cref="ApplyAsync"/>/<see cref="ReplaceAsync"/> callers are serialized by an
/// async-aware <see cref="SemaphoreSlim"/> (not <see langword="lock"/>, since the critical section
/// awaits).
/// </para>
/// <para>
/// <b>Cancellation and errors (design decisions 4, 7; ADR-0002 decision rule 3).</b> A canceled
/// <see cref="CancellationToken"/> is observed only before the write's commit point and throws
/// <see cref="OperationCanceledException"/>, exactly like <see cref="InMemoryStateStore"/>. IO
/// exceptions (<see cref="System.IO.IOException"/>, <see cref="UnauthorizedAccessException"/>)
/// are caught at the IO call site and returned as <see cref="StorageErrorKind.IoFailure"/> results
/// carrying the underlying message; they are never allowed to mask a genuine
/// <see cref="OperationCanceledException"/>.
/// </para>
/// </remarks>
public sealed class FileStateStore : IStateStore
{
    private readonly string _path;
    private readonly string _tmpPath;
    private readonly string _lockPath;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly IFileStoreTestInterceptor? _interceptor;
    private FileStream? _lockStream;
    private State _current;
    private volatile bool _disposed;

    private FileStateStore(
        string path, string tmpPath, string lockPath, FileStream lockStream, State initial, IFileStoreTestInterceptor? interceptor)
    {
        _path = path;
        _tmpPath = tmpPath;
        _lockPath = lockPath;
        _lockStream = lockStream;
        _current = initial;
        _interceptor = interceptor;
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

    /// <summary>
    /// Opens (or initializes) a durable, single-writer store at <paramref name="path"/>: an
    /// existing file is loaded and validated through <c>StateSerializer.Deserialize</c>; a missing
    /// path is initialized to <see cref="State.Empty"/> and that empty state is written durably
    /// immediately, so a crash right after opening a brand-new store still finds a valid file on
    /// the next <see cref="OpenAsync(string, CancellationToken)"/>. Takes an exclusive OS lock on <c>{path}.lock</c> for the
    /// returned store's lifetime; any stale <c>{path}.tmp</c> left by a previous interrupted write
    /// is deleted, since it can never be the durably-committed file (see the type remarks).
    /// </summary>
    /// <param name="path">The path to the state file; may be relative or absolute.</param>
    /// <param name="cancellationToken">Observed before any durable effect; a canceled token throws <see cref="OperationCanceledException"/>.</param>
    /// <returns>
    /// A successful result carrying the opened store, or a failure result carrying a
    /// <see cref="StorageError"/>: <see cref="StorageErrorKind.IoFailure"/> if the path is already
    /// locked by another store or an IO error occurs, or any <c>StateSerializer.Deserialize</c>
    /// error (<see cref="StorageErrorKind.MalformedDocument"/>, <see cref="StorageErrorKind.UnsupportedFormatVersion"/>,
    /// <see cref="StorageErrorKind.InvalidFact"/>) if an existing file fails validation.
    /// </returns>
    public static ValueTask<Result<FileStateStore, StorageError>> OpenAsync(
        string path, CancellationToken cancellationToken = default) =>
        OpenAsync(path, interceptor: null, cancellationToken);

    /// <summary>Test-only overload accepting the internal write-path interceptor (see <see cref="IFileStoreTestInterceptor"/>).</summary>
    internal static async ValueTask<Result<FileStateStore, StorageError>> OpenAsync(
        string path, IFileStoreTestInterceptor? interceptor, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();

        var fullPath = Path.GetFullPath(path);
        var lockPath = fullPath + ".lock";
        var tmpPath = fullPath + ".tmp";

        FileStream lockStream;
        try
        {
            lockStream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            return Fail<FileStateStore>(
                StorageErrorKind.IoFailure,
                $"Could not acquire the exclusive lock '{lockPath}' ({ex.Message}); another Planter.Storage.Files store likely already has '{fullPath}' open - close it before opening this path again.",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Fail<FileStateStore>(
                StorageErrorKind.IoFailure,
                $"Could not acquire the exclusive lock '{lockPath}' ({ex.Message}); check filesystem permissions for the containing directory.",
                ex.Message);
        }

        try
        {
            // Any ".tmp" found here predates this OpenAsync call. A successful commit always
            // promotes it onto the real file via File.Move, so a leftover here can only be debris
            // from a write interrupted before that promote - it is stale by construction and never
            // the durably-committed file, so deleting it is always safe.
            TryDeleteFile(tmpPath);

            var existed = File.Exists(fullPath);
            State initial;

            if (existed)
            {
                string json;
                try
                {
                    json = await File.ReadAllTextAsync(fullPath, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    await lockStream.DisposeAsync().ConfigureAwait(false);
                    return Fail<FileStateStore>(
                        StorageErrorKind.IoFailure,
                        $"Could not read '{fullPath}' ({ex.Message}); check that the file is not held by another process, then retry.",
                        ex.Message);
                }
                catch (UnauthorizedAccessException ex)
                {
                    await lockStream.DisposeAsync().ConfigureAwait(false);
                    return Fail<FileStateStore>(
                        StorageErrorKind.IoFailure,
                        $"Could not read '{fullPath}' ({ex.Message}); check filesystem permissions.",
                        ex.Message);
                }

                var deserialized = StateSerializer.Deserialize(json);
                if (!deserialized.IsSuccess)
                {
                    await lockStream.DisposeAsync().ConfigureAwait(false);
                    return Result.Failure<FileStateStore, StorageError>(deserialized.Error);
                }

                initial = deserialized.Value;
            }
            else
            {
                initial = State.Empty;
            }

            var store = new FileStateStore(fullPath, tmpPath, lockPath, lockStream, initial, interceptor);

            if (!existed)
            {
                var initialCommit = await store.CommitAsync(State.Empty, cancellationToken).ConfigureAwait(false);
                if (!initialCommit.IsSuccess)
                {
                    await store.DisposeAsync().ConfigureAwait(false);
                    return Result.Failure<FileStateStore, StorageError>(initialCommit.Error);
                }
            }

            return Result.Success<FileStateStore, StorageError>(store);
        }
        catch (OperationCanceledException)
        {
            await lockStream.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="retractions"/> or <paramref name="assertions"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">This store has been disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled before the commit point.</exception>
    public async ValueTask<Result<State, StorageError>> ApplyAsync(
        IEnumerable<GroundFact> retractions,
        IEnumerable<GroundFact> assertions,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(retractions);
        ArgumentNullException.ThrowIfNull(assertions);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();

            var updated = Volatile.Read(ref _current).Apply(retractions, assertions);
            return await CommitAsync(updated, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">This store has been disposed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was canceled before the commit point.</exception>
    public async ValueTask<Result<State, StorageError>> ReplaceAsync(
        State state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();

            return await CommitAsync(state, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>
    /// Releases this store's exclusive lock on <c>{path}.lock</c> and deletes that lock file.
    /// Every subsequent call to <see cref="Current"/>, <see cref="ApplyAsync"/>, or
    /// <see cref="ReplaceAsync"/> throws <see cref="ObjectDisposedException"/> — the same rule
    /// <see cref="InMemoryStateStore"/> follows. Safe to call more than once.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _writeLock.Dispose();

        var lockStream = _lockStream;
        _lockStream = null;
        if (lockStream is not null)
        {
            await lockStream.DisposeAsync().ConfigureAwait(false);
            TryDeleteFile(_lockPath);
        }
    }

    // The write path shared by ApplyAsync/ReplaceAsync's committed batch and OpenAsync's initial
    // write of a brand-new store's empty state. Cancellation is deliberately not checked anywhere
    // in this method: by the time a caller reaches here it already passed the pre-commit check,
    // and once the write path starts, ADR-0002 decision rule 3 requires it to either land complete
    // or fail as an IoFailure - never leave a torn or ambiguous state.
    private async ValueTask<Result<State, StorageError>> CommitAsync(State newState, CancellationToken cancellationToken)
    {
        var json = StateSerializer.Serialize(newState);
        var bytes = Encoding.UTF8.GetBytes(json);

        try
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.Create,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous,
            };

            await using (var tmpStream = new FileStream(_tmpPath, options))
            {
                await tmpStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await tmpStream.FlushAsync(cancellationToken).ConfigureAwait(false);
                _interceptor?.AfterTempWritten();

                tmpStream.Flush(true);
                _interceptor?.AfterFlush();
            }

            _interceptor?.BeforeReplace();
            File.Move(_tmpPath, _path, overwrite: true);

            Volatile.Write(ref _current, newState);
            return Result.Success<State, StorageError>(newState);
        }
        catch (IOException ex)
        {
            return Fail<State>(
                StorageErrorKind.IoFailure,
                $"Could not durably write '{_path}' ({ex.Message}); check disk space and permissions, then retry the write.",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Fail<State>(
                StorageErrorKind.IoFailure,
                $"Could not durably write '{_path}' ({ex.Message}); check filesystem permissions.",
                ex.Message);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best-effort cleanup only; a failure here never blocks the caller's own operation.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup only; a failure here never blocks the caller's own operation.
        }
    }

    private static Result<TValue, StorageError> Fail<TValue>(StorageErrorKind kind, string message, string innerExceptionMessage) =>
        Result.Failure<TValue, StorageError>(new StorageError(kind, message, innerExceptionMessage));
}