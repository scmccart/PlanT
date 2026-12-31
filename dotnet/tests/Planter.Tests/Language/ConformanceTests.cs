using Xunit;

namespace Planter.Tests.Language;

/// <summary>
/// The shared language conformance suite: every case under the root <c>fixtures/language/</c>,
/// linked into the test output by <c>Planter.Tests.csproj</c>, runs as its own test. A case that
/// fails here is a bug in this implementation, never a valid variation (ADR-0011).
/// </summary>
public class ConformanceTests
{
    private static readonly ConformanceCases Cases = ConformanceRunner.Discover(ConformanceRunner.Root);

    /// <summary>Every load case's name.</summary>
    public static TheoryData<string> LoadCases => [.. Cases.Load];

    /// <summary>Every write case's name.</summary>
    public static TheoryData<string> WriteCases => [.. Cases.Write];

    [Theory]
    [MemberData(nameof(LoadCases))]
    public void Load(string name) => ConformanceRunner.RunLoadCaseFiles(ConformanceRunner.Root, name);

    [Theory]
    [MemberData(nameof(WriteCases))]
    public void Write(string name) => ConformanceRunner.RunWriteCaseFile(ConformanceRunner.Root, name);

    [Fact]
    public void EveryFileInTheCaseFolders_BelongsToACase() =>
        Assert.True(Cases.Problems.IsEmpty, "malformed case files:\n" + string.Join("\n", Cases.Problems));

    [Fact]
    public void TheSuite_HasLoadAndWriteCases()
    {
        Assert.NotEmpty(Cases.Load);
        Assert.NotEmpty(Cases.Write);
    }
}