using System.Linq;
using System.Text.Json;

using Planter.ScenarioTests;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Unification;

/// <summary>
/// Runs the shared substitution-equality fixture (<c>fixtures/unification/substitution-equality.json</c>)
/// through the public unifier. The fixture pins ADR-0006's contract — substitution equality is
/// walked resolution — as language-neutral data every port's unit tests consume, the way the
/// scenario corpus is shared; <c>fixtures/README.md</c> is the format contract and lists the case
/// names every runner must find. The Rust twin is
/// <c>rust/crates/planter-unification/tests/substitution_equality_fixture.rs</c>.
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
            var term = ToTerm(caseName, side, index, entry.Term.Value);
            var extended = Unifier.Unify(variable, term, theta);
            Assert.True(
                extended is not null,
                $"case '{caseName}', {side}[{index}]: unifying {variable} with {term} under {theta} failed; the fixture is malformed");
            theta = extended;
        }

        return theta;
    }

    /// <summary>
    /// An explicitly typed term (<c>fixtures/README.md</c>, "Entry shape"): an object with exactly
    /// one of the five keys, whose value has the key's type. Read from the raw element rather than
    /// a typed DTO so that a JSON <c>null</c> or a value of the wrong kind is rejected instead of
    /// being mistaken for an absent key — the shape serde's tagged enum enforces in the Rust runner.
    /// </summary>
    private static Term ToTerm(string caseName, string side, int index, JsonElement dto)
    {
        var where = $"case '{caseName}', {side}[{index}]";
        Assert.True(
            dto.ValueKind == JsonValueKind.Object && dto.EnumerateObject().Count() == 1,
            $"{where}: a term must be an object with exactly one of variable/string/long/double/bool");

        var property = dto.EnumerateObject().Single();
        var value = property.Value;
        Term? term = property.Name switch
        {
            "variable" when value.ValueKind == JsonValueKind.String => new Variable(value.GetString()!),
            "string" when value.ValueKind == JsonValueKind.String => Constant.Of(value.GetString()!),
            "long" when value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var longValue) => Constant.Of(longValue),
            "double" when value.ValueKind == JsonValueKind.Number => Constant.Of(value.GetDouble()),
            "bool" when value.ValueKind is JsonValueKind.True or JsonValueKind.False => Constant.Of(value.GetBoolean()),
            _ => null,
        };

        Assert.True(term is not null, $"{where}: term key '{property.Name}' has no {property.Name}-typed value ({value.ValueKind})");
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

        public JsonElement? Term { get; set; }
    }
}