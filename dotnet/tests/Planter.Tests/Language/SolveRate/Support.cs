using System.Collections.Immutable;
using System.Linq;
using System.Text;

using Planter.Planning;

using Xunit;

namespace Planter.Tests.Language.SolveRate;

/// <summary>
/// Shared by the solve-rate unit tests: made-up outcomes and worlds, and scratch copies of the
/// fixture held in memory. Nothing here writes a file.
/// </summary>
internal static class Support
{
    public static Observation Solved(double cost, int expanded = 1, int created = 2) =>
        new Solved(cost, expanded, created);

    public static Observation Failed(PlanningFailureKind kind, int expanded = 1, int created = 2) =>
        new Failed(kind, expanded, created);

    public static Observation Invalid(int expanded = 1, int created = 2) =>
        new InvalidPlan("PreconditionsNotMet", expanded, created);

    public static ReferenceGoal Can(long leastCost, params string[] goal) =>
        new([.. goal], Answer.Solvable, leastCost);

    public static ReferenceGoal Cannot(params string[] goal) => new([.. goal], Answer.Impossible);

    public static ReferenceGoal AtStart(params string[] goal) => new([.. goal], Answer.HoldsAtStart);

    /// <summary>A world with made-up reference goals; its text is never loaded.</summary>
    public static WorldCase World(string type, string problem, string model, params ReferenceGoal[] goals) =>
        new($"{problem}.{model}", type, problem, model, "", UsesNumbers: false, [.. goals], null);

    public static FixtureFile TextFile(string name, string text) => new(name, [.. Encoding.UTF8.GetBytes(text)]);

    /// <summary>A copy of the real fixture that keeps only the named worlds.</summary>
    public static FixtureSnapshot Scratch(params string[] worlds)
    {
        var real = Shell.ReadSnapshot(Shell.FixtureRoot);
        bool Belongs(FixtureFile file) => worlds.Any(name => file.Name.StartsWith(name + ".", StringComparison.Ordinal));
        return real with
        {
            Folders = [.. real.Folders
                .Select(folder => folder with { Files = [.. folder.Files.Where(Belongs)] })
                .Where(folder => !folder.Files.IsEmpty)],
        };
    }

    /// <summary>
    /// <paramref name="snapshot"/> with the file at <paramref name="path"/> replaced, added, or (with
    /// <see langword="null"/>) removed.
    /// </summary>
    public static FixtureSnapshot Edit(FixtureSnapshot snapshot, string path, string? text)
    {
        ImmutableArray<FixtureFile> Change(ImmutableArray<FixtureFile> files, string name) =>
            [.. files.Where(file => file.Name != name), .. text is null ? Array.Empty<FixtureFile>() : [TextFile(name, text)]];

        if (path.Split('/') is not [var folder, var file])
        {
            return snapshot with { Files = Change(snapshot.Files, path) };
        }

        var folders = snapshot.Folders.Any(f => f.Name == folder)
            ? snapshot.Folders
            : snapshot.Folders.Add(new TypeFolder(folder, [], []));
        return snapshot with
        {
            Folders = [.. folders.Select(f => f.Name == folder ? f with { Files = Change(f.Files, file) } : f)],
        };
    }

    /// <summary>The text of the file at <paramref name="path"/>, which must exist.</summary>
    public static string Read(FixtureSnapshot snapshot, string path)
    {
        var parts = path.Split('/');
        var files = parts.Length == 1 ? snapshot.Files : snapshot.Folders.Single(f => f.Name == parts[0]).Files;
        return Encoding.UTF8.GetString(files.Single(file => file.Name == parts[^1]).Bytes.AsSpan());
    }

    /// <summary>The measurement of a fixture that must be sound.</summary>
    public static Measurement Sound(FixtureSnapshot snapshot)
    {
        var (measurement, faults) = Fixture.Read(snapshot);
        Assert.Empty(faults);
        Assert.NotNull(measurement);
        return measurement;
    }
}

/// <summary>A sink that keeps what it is given.</summary>
internal sealed class MemorySink : ISummarySink
{
    public string? Text { get; private set; }

    public void Clear() => Text = null;

    public void Write(string text) => Text = text;
}