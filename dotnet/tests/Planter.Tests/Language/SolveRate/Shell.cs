using System.Collections.Immutable;
using System.Linq;
using System.Reflection;

namespace Planter.Tests.Language.SolveRate;

/// <summary>The effects of the measurement: reading the fixture folder, planning on threads, and writing the summary.</summary>
internal static class Shell
{
    /// <summary>The most worlds planned at once.</summary>
    private const int MaxThreads = 4;

    /// <summary>The shared fixture as linked into the test output (see <c>Planter.Tests.csproj</c>).</summary>
    public static string FixtureRoot { get; } = Path.Combine(AppContext.BaseDirectory, "SharedFixtures", "solve-rate");

    /// <summary>Where this port writes its summary: under <c>artifacts/</c>, which the project file names.</summary>
    public static string SummaryPath { get; } = typeof(Shell).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "SolveRateSummaryPath")
        .Value!;

    /// <summary>Reads the fixture folder into a value.</summary>
    public static FixtureSnapshot ReadSnapshot(string root) =>
        new(
            Files(root),
            [.. Directory.EnumerateDirectories(root)
                .Order(StringComparer.Ordinal)
                .Select(folder => new TypeFolder(
                    Path.GetFileName(folder),
                    Files(folder),
                    [.. Directory.EnumerateDirectories(folder).Select(inner => Path.GetFileName(inner)).Order(StringComparer.Ordinal)]))]);

    private static ImmutableArray<FixtureFile> Files(string folder) =>
        [.. Directory.EnumerateFiles(folder)
            .Order(StringComparer.Ordinal)
            .Select(path => new FixtureFile(Path.GetFileName(path), [.. File.ReadAllBytes(path)]))];

    /// <summary>
    /// Plans each task on a thread of its own, a few at a time. A planning call is pure and every
    /// task loads its own world, so the threads share nothing.
    /// </summary>
    public static Execute PlanOnThreads { get; } = tasks => Run.InLanes(
        tasks,
        Math.Min(MaxThreads, Environment.ProcessorCount),
        task => Task.Factory.StartNew(
            () => Planning.Plan(task),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default));
}

/// <summary>The summary file.</summary>
internal sealed class SummaryFile(string path) : ISummarySink
{
    public void Clear()
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public void Write(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}