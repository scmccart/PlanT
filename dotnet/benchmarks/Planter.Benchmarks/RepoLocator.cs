namespace Planter.Benchmarks;

/// <summary>Locates the repo root from any process's own output directory, by walking up to <c>Planter.slnx</c>.</summary>
/// <remarks>
/// Shared by <see cref="BenchmarkConfig"/> (to redirect BenchmarkDotNet's artifacts under the
/// already-gitignored <c>artifacts/</c> directory) and <see cref="NodesExpandedStore"/> (whose
/// file-backed hand-off needs a location both the host process and BenchmarkDotNet's isolated
/// per-benchmark child processes can independently resolve to the same path).
/// </remarks>
internal static class RepoLocator
{
    public static string RepoRoot { get; } = Locate();

    private static string Locate()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Planter.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException(
                $"Could not locate the repo root (Planter.slnx) above '{AppContext.BaseDirectory}'.");
    }
}