using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

using PlanT.ScenarioTests;
using PlanT.Terms;
using PlanT.Unification;

using Xunit;

namespace PlanT.Tests.Unification;

/// <summary>
/// Runs the shared substitution-equality fixture (<c>fixtures/unification/substitution-equality.json</c>)
/// through the public unifier. The fixture pins ADR-0006's contract — substitution equality is
/// walked resolution — as language-neutral data every port's unit tests consume, the way the
/// scenario corpus is shared; <c>fixtures/README.md</c> is the format contract and lists the case
/// names every runner must find. The Rust twin is
/// <c>rust/crates/plant-unification/tests/substitution_equality_fixture.rs</c>.
/// </summary>
/// <remarks>
/// Each side is built by folding <see cref="Unifier.Unify(Term, Term, Substitution)"/> over its
/// entries in order from <see cref="Substitution.Empty"/>, never through <c>Bind</c> — the shape of
/// the resulting map is a consequence of unification order, which is exactly the divergence the
/// fixture is about. A unification failure while building a side fails the case by name and never
/// yields a verdict. On <c>equal: true</c> .NET additionally asserts <see cref="object.GetHashCode"/>
/// agreement (Rust's <c>Substitution</c> has no hash, so that assertion is .NET-only).
/// </remarks>
public class SubstitutionEqualityFixtureTests
{
    /// <summary>
    /// The case names <c>fixtures/README.md</c> requires every implementation's fixture test to
    /// find — mirrors the corpus runner's required-areas meta-check, so a port cannot silently
    /// skip the headline case.
    /// </summary>
    private static readonly string[] RequiredCases =
    [
        "different-shape-same-resolution",
        "same-bindings-different-order",
        "different-variable-sets",
        "unbound-terminals-differ",
        "bound-versus-empty",
        "long-chain-different-shapes",
        "different-constants",
    ];

    private static readonly string FixturePath =
        Path.Combine(AppContext.BaseDirectory, "SharedFixtures", "unification", "substitution-equality.json");

    private static readonly Lazy<Dictionary<string, CaseDto>> Cases = new(LoadCases);

    public static TheoryData<string> CaseNames => new(Cases.Value.Keys.ToArray());

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void EveryCase_MatchesItsVerdict(string caseName)
    {
        var fixtureCase = Cases.Value[caseName];
        var left = BuildSide(caseName, "left", fixtureCase.Left);
        var right = BuildSide(caseName, "right", fixtureCase.Right);

        Assert.True(
            left.Equals(right) == fixtureCase.Equal,
            $"case '{caseName}': expected left {(fixtureCase.Equal ? "==" : "!=")} right, but left = {left} and right = {right}");

        if (fixtureCase.Equal)
        {
            Assert.Equal(left.GetHashCode(), right.GetHashCode());
        }
    }

    [Fact]
    public void EveryRequiredCase_IsPresent()
    {
        var missing = RequiredCases.Where(static name => !Cases.Value.ContainsKey(name)).ToArray();

        Assert.True(
            missing.Length == 0,
            $"fixture '{FixturePath}' is missing required cases [{string.Join(", ", missing)}] (see fixtures/README.md)");
    }

    private static Dictionary<string, CaseDto> LoadCases()
    {
        var fixture = JsonSerializer.Deserialize<FixtureDto>(File.ReadAllText(FixturePath), ScenarioLoader.JsonOptions)
            ?? throw new InvalidOperationException($"fixture '{FixturePath}' deserialized to null");
        var cases = fixture.Cases ?? throw new InvalidOperationException($"fixture '{FixturePath}' has no 'cases'");
        Assert.NotEmpty(cases);

        var byName = new Dictionary<string, CaseDto>(StringComparer.Ordinal);
        foreach (var fixtureCase in cases)
        {
            var name = fixtureCase?.Name ?? throw new InvalidOperationException($"fixture '{FixturePath}' has a case without a name");
            if (!byName.TryAdd(name, fixtureCase))
            {
                throw new InvalidOperationException($"fixture '{FixturePath}' has a duplicate case name '{name}'");
            }
        }

        return byName;
    }

    /// <summary>
    /// Builds one side by unifying its entries in order from the empty substitution. A unification
    /// failure is a fixture error naming the case, side, and entry — never a verdict.
    /// </summary>
    private static Substitution BuildSide(string caseName, string side, EntryDto?[]? entries)
    {
        Assert.True(entries is not null, $"case '{caseName}': '{side}' is missing");

        var theta = Substitution.Empty;
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            Assert.True(entry is not null, $"case '{caseName}', {side}[{index}]: entry is null");
            Assert.True(entry.Variable is not null, $"case '{caseName}', {side}[{index}]: 'variable' is missing");
            Assert.True(entry.Term is not null, $"case '{caseName}', {side}[{index}]: 'term' is missing");

            var variable = new Variable(entry.Variable);
            var term = ToTerm(caseName, side, index, entry.Term);
            var extended = Unifier.Unify(variable, term, theta);
            Assert.True(
                extended is not null,
                $"case '{caseName}', {side}[{index}]: unifying {variable} with {term} under {theta} failed; the fixture is malformed");
            theta = extended;
        }

        return theta;
    }

    /// <summary>An explicitly typed term (<c>fixtures/README.md</c>, "Entry shape"): exactly one of the five keys.</summary>
    private static Term ToTerm(string caseName, string side, int index, TermDto dto)
    {
        var populated = 0;
        Term? term = null;

        if (dto.Variable is not null)
        {
            populated++;
            term = new Variable(dto.Variable);
        }

        if (dto.StringValue is not null)
        {
            populated++;
            term = Constant.Of(dto.StringValue);
        }

        if (dto.LongValue is { } longValue)
        {
            populated++;
            term = Constant.Of(longValue);
        }

        if (dto.DoubleValue is { } doubleValue)
        {
            populated++;
            term = Constant.Of(doubleValue);
        }

        if (dto.BoolValue is { } boolValue)
        {
            populated++;
            term = Constant.Of(boolValue);
        }

        Assert.True(
            populated == 1 && term is not null,
            $"case '{caseName}', {side}[{index}]: a term must have exactly one of variable/string/long/double/bool, found {populated}");
        return term;
    }

    private sealed class FixtureDto
    {
        public CaseDto?[]? Cases { get; set; }
    }

    private sealed class CaseDto
    {
        public string? Name { get; set; }

        public EntryDto?[]? Left { get; set; }

        public EntryDto?[]? Right { get; set; }

        public bool Equal { get; set; }
    }

    private sealed class EntryDto
    {
        public string? Variable { get; set; }

        public TermDto? Term { get; set; }
    }

    private sealed class TermDto
    {
        public string? Variable { get; set; }

        [JsonPropertyName("string")]
        public string? StringValue { get; set; }

        [JsonPropertyName("long")]
        public long? LongValue { get; set; }

        [JsonPropertyName("double")]
        public double? DoubleValue { get; set; }

        [JsonPropertyName("bool")]
        public bool? BoolValue { get; set; }
    }
}