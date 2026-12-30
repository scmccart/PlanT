using Planter.Storage.Files;

namespace Planter.Storage.Tests;

/// <summary>
/// Test-only <see cref="IFileStoreTestInterceptor"/> that records every write-path stage in the
/// order it fires and can optionally throw an <see cref="IOException"/> from
/// <see cref="BeforeReplace"/> to simulate an interruption immediately before the atomic promote
/// (a "kill point") without a real process crash.
/// </summary>
internal sealed class RecordingInterceptor : IFileStoreTestInterceptor
{
    public List<string> Stages { get; } = [];

    public bool ThrowOnBeforeReplace { get; set; }

    public void AfterTempWritten() => Stages.Add(nameof(AfterTempWritten));

    public void AfterFlush() => Stages.Add(nameof(AfterFlush));

    public void BeforeReplace()
    {
        Stages.Add(nameof(BeforeReplace));
        if (ThrowOnBeforeReplace)
        {
            throw new IOException("Simulated crash injected by a test, immediately before the atomic replace.");
        }
    }
}