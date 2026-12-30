namespace Planter.Storage.Files;

/// <summary>
/// Test-only instrumentation seam for <see cref="FileStateStore"/>'s write path. Fires at three
/// named stages between finishing the temp-file write and completing the atomic promote, so
/// tests can observe write-path ordering (flush-before-replace) and simulate an interruption at a
/// precise point (a "kill point" immediately before the atomic replace) without a real process
/// crash. Internal and never part of the public surface — reached only through
/// <see cref="FileStateStore"/>'s internal test-only <c>OpenAsync</c> overload, which the test
/// project reaches via <c>InternalsVisibleTo</c>.
/// </summary>
internal interface IFileStoreTestInterceptor
{
    /// <summary>Fires after the serialized document has been fully written to the temp file, before it is forced to disk.</summary>
    void AfterTempWritten();

    /// <summary>Fires immediately after the temp file's contents have been forced to disk (<c>FileStream.Flush(true)</c>).</summary>
    void AfterFlush();

    /// <summary>Fires immediately before the atomic promote (the temp file replacing the target file) begins.</summary>
    void BeforeReplace();
}