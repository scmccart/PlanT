using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Jobs;

namespace Planter.Benchmarks;

/// <summary>
/// The one config every benchmark class in this suite shares, so a single run produces the one
/// machine-readable artifact the design calls for (openspec/changes/archive/2026-07-07-benchmarking-and-performance/design.md
/// design decision 4: "one artifact carries all three metrics per problem").
/// </summary>
public static class BenchmarkConfig
{
    /// <summary>Builds the shared config: memory diagnosis, nodes-expanded, a full JSON export, and a joined summary across every benchmark class in the run.</summary>
    public static IConfig Create()
    {
        // Runs once in the host process, before any benchmark case's child process starts -
        // clears stale nodes-expanded hand-off files from a previous run (see the store's remarks
        // on why a file-backed hand-off is needed at all).
        NodesExpandedStore.Reset();

        return ManualConfig.Create(DefaultConfig.Instance)
            // ConfigOptions.JoinSummary makes BenchmarkSwitcher.RunAllJoined produce ONE Summary
            // (and therefore one exported report) spanning every benchmark class passed to it,
            // rather than one per class - the mechanism the design's "one JSON artifact... for
            // every benchmark" Done criterion relies on.
            .WithOptions(ConfigOptions.JoinSummary)
            .AddDiagnoser(MemoryDiagnoser.Default)
            .AddDiagnoser(new NodesExpandedDiagnoser())
            .AddColumn(new NodesExpandedColumn())
            .AddExporter(JsonExporter.Full)
            // A short-run job is appropriate for a suite this size (13 scaling-axis param sets
            // plus the game scenario, all landing in one CI-friendly local run); Task 4's
            // out-of-band comparison uses generous thresholds specifically to absorb the extra
            // noise a short job accepts in exchange for run time.
            .AddJob(Job.ShortRun)
            // Redirects BenchmarkDotNet's own output under the repo-root "artifacts" directory,
            // which .gitignore already excludes (top-level "artifacts/" entry) - benchmark run
            // outputs must never be committed, and this avoids needing a dedicated ignore rule
            // for BenchmarkDotNet's own default "BenchmarkDotNet.Artifacts" folder name.
            .WithArtifactsPath(Path.Combine(RepoLocator.RepoRoot, "artifacts", "benchmarks"));
    }
}