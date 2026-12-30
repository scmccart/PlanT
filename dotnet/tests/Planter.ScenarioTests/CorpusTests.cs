using System.Collections.Immutable;
using System.Linq;

using Xunit;

namespace Planter.ScenarioTests;

/// <summary>
/// The corpus's single acceptance theory: every file under <c>Corpus/**/*.json</c> (copied to the
/// output directory as <c>Content</c>) becomes one test case, auto-discovered by
/// <see cref="ScenarioFiles"/> — dropping a new file in the corpus adds a test, no runner change
/// (openspec/changes/archive/2026-07-07-scenario-test-corpus/design.md design decision 3).
/// </summary>
public class CorpusTests
{
    private static readonly string CorpusRoot = Path.Combine(AppContext.BaseDirectory, "Corpus");

    /// <summary>
    /// Every area the corpus's coverage plan calls for (openspec/changes/archive/2026-07-07-scenario-test-corpus/design.md's
    /// Corpus Coverage Plan), Forward, which holds the forward progression scenarios, and Numbers,
    /// which holds those that compare and compute numbers.
    /// </summary>
    private static readonly ImmutableArray<string> RequiredAreas =
        ["Domains", "Bindings", "Soundness", "Failures", "Forward", "Limits", "Numbers", "Validation"];

    /// <summary>Enumerates every scenario file's path relative to <see cref="CorpusRoot"/>, sorted for stable test ordering.</summary>
    public static TheoryData<string> ScenarioFiles()
    {
        var data = new TheoryData<string>();

        if (!Directory.Exists(CorpusRoot))
        {
            return data;
        }

        var files = Directory.EnumerateFiles(CorpusRoot, "*.json", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(CorpusRoot, path))
            .OrderBy(static path => path, StringComparer.Ordinal);

        foreach (var file in files)
        {
            data.Add(file);
        }

        return data;
    }

    public static TheoryData<string> RequiredAreaNames()
    {
        var data = new TheoryData<string>();
        foreach (var area in RequiredAreas)
        {
            data.Add(area);
        }

        return data;
    }

    /// <summary>
    /// Loads and checks one scenario. A malformed file surfaces as this test's failure via the
    /// propagating <see cref="ScenarioLoadException"/> — never a skip (design decision 4).
    /// </summary>
    [Theory]
    [MemberData(nameof(ScenarioFiles))]
    public void Run(string relativePath)
    {
        var scenario = ScenarioLoader.Load(Path.Combine(CorpusRoot, relativePath));

        ExpectationChecker.Check(relativePath, scenario);
    }

    [Fact]
    public void Corpus_IsNotEmpty()
    {
        Assert.True(
            Directory.Exists(CorpusRoot)
                && Directory.EnumerateFiles(CorpusRoot, "*.json", SearchOption.AllDirectories).Any(),
            $"Expected at least one scenario file under '{CorpusRoot}'.");
    }

    [Theory]
    [MemberData(nameof(RequiredAreaNames))]
    public void Corpus_HasAtLeastOneFileInArea(string area)
    {
        var areaPath = Path.Combine(CorpusRoot, area);
        Assert.True(
            Directory.Exists(areaPath) && Directory.EnumerateFiles(areaPath, "*.json", SearchOption.AllDirectories).Any(),
            $"Expected at least one scenario file under 'Corpus/{area}'.");
    }
}