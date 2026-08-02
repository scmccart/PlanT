namespace PlanT.Storage;

/// <summary>
/// The kinds of expected failure <see cref="StateSerializer"/> and the storage backends (the
/// <c>IStateStore</c> contract and its implementations, Epic 08 Tasks 2-3) can report. Failures
/// here are railway values, never exceptions (see
/// docs/reference/railway-oriented-programming.md) — a persistence layer's environment troubles
/// (corrupt files, IO errors) are expected outcomes a host handles, not bugs.
/// </summary>
public enum StorageErrorKind
{
    /// <summary>
    /// The document is not well-formed JSON, or is missing or misshapes the
    /// <c>format</c>/<c>version</c>/<c>facts</c> header fields.
    /// </summary>
    MalformedDocument,

    /// <summary>
    /// The document's <c>version</c> field names a format version this <c>PlanT.Storage</c> does
    /// not support. The migration seam: a future format change bumps the version rather than
    /// silently reinterpreting an old or newer document.
    /// </summary>
    UnsupportedFormatVersion,

    /// <summary>
    /// A fact in the document fails validation: an unknown or missing argument type tag, a
    /// non-finite double, an empty functor, or a malformed argument shape.
    /// </summary>
    InvalidFact,

    /// <summary>
    /// An IO operation failed (permissions, disk full, a lock conflict). Produced by store
    /// implementations (Epic 08 Tasks 2-3) at the IO call site; never produced by
    /// <see cref="StateSerializer"/>, which performs no IO.
    /// </summary>
    IoFailure,
}

/// <summary>
/// An expected failure from <see cref="StateSerializer"/> or a storage backend: which kind of
/// failure occurred, and a human-readable message stating what is wrong and then how to act.
/// </summary>
/// <param name="Kind">Which kind of failure occurred.</param>
/// <param name="Message">A human-readable message: what is wrong, then how to act.</param>
/// <param name="InnerExceptionMessage">
/// The message of the underlying exception this error wraps, if any. Populated only for
/// <see cref="StorageErrorKind.IoFailure"/> results produced by store implementations (Epic 08
/// Tasks 2-3); <see cref="StateSerializer"/> never sets it.
/// </param>
public sealed record StorageError(StorageErrorKind Kind, string Message, string? InnerExceptionMessage = null);