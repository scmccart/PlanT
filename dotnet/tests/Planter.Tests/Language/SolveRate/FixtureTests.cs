using System.Linq;
using System.Text.RegularExpressions;

using Xunit;

using static Planter.Tests.Language.SolveRate.Support;

namespace Planter.Tests.Language.SolveRate;

/// <summary>
/// Every missing or malformed file fails the run and is named (<c>fixtures/solve-rate/README.md</c>,
/// "Malformed files fail the run"), each on a scratch copy of the fixture held in memory.
/// </summary>
public class FixtureTests
{
    private const string Folder = "borrow-and-return";
    private const string Plant = Folder + "/smith.plain.plant";
    private const string Reference = Folder + "/smith.plain.reference.json";
    private const string Baseline = Folder + "/smith.plain.baseline.json";
    private const string ByDefault = """{ "name": "default", "options": {} }""";

    /// <summary>
    /// One broken copy: what a fault must say, which includes the file's name, and whether the fixture
    /// can still be measured, so that a summary is written.
    /// </summary>
    private sealed record Case(Func<FixtureSnapshot> Snapshot, string Fault, bool Measurable = false);

    private static FixtureSnapshot Real() => Scratch("smith.plain");

    /// <summary>The first match of <paramref name="pattern"/> in the file, which must hold one, replaced.</summary>
    private static FixtureSnapshot Replaced(string path, string pattern, string replacement)
    {
        var snapshot = Real();
        var text = Support.Read(snapshot, path);
        var changed = new Regex(pattern).Replace(text, replacement, 1);
        Assert.NotEqual(text, changed);
        return Edit(snapshot, path, changed);
    }

    private static FixtureSnapshot Configurations(string entries) =>
        Edit(Real(), "configurations.json", $$"""{ "configurations": [ {{entries}} ] }""");

    private static FixtureSnapshot Options(string options) =>
        Configurations($$"""{{ByDefault}}, { "name": "other", "options": {{options}} }""");

    private static readonly Dictionary<string, Case> Cases = new(StringComparer.Ordinal)
    {
        ["bounds missing"] = new(() => Edit(Real(), "bounds.json", null), @"^bounds\.json: is missing"),
        ["bounds not JSON"] = new(() => Edit(Real(), "bounds.json", "{"), @"^bounds\.json: malformed JSON"),
        ["bounds with an unknown property"] = new(
            () => Replaced("bounds.json", @"\{", """{ "timeoutMs": 5,"""), @"^bounds\.json: .*'timeoutMs'"),
        ["bounds with a repeated property"] = new(
            () => Replaced("bounds.json", @"\{", """{ "maxIterations": 5,"""), @"^bounds\.json: malformed JSON: .*[Dd]uplicate"),
        ["bounds with a fraction"] = new(
            () => Replaced("bounds.json", ", \"max", ".0, \"max"), @"^bounds\.json: 'maxIterations' is not a whole number"),
        ["configurations missing"] = new(
            () => Edit(Real(), "configurations.json", null), @"^configurations\.json: is missing"),
        ["configurations without default"] = new(
            () => Configurations("""{ "name": "other", "options": {} }"""),
            @"^configurations\.json: there is no configuration 'default'"),
        ["default not first"] = new(
            () => Configurations($$"""{ "name": "other", "options": {} }, {{ByDefault}}"""),
            @"^configurations\.json: configuration 'default' is not first"),
        ["default with an option"] = new(
            () => Configurations("""{ "name": "default", "options": { "branchOverTiedConditions": false } }"""),
            @"^configurations\.json: .*'default' sets no option"),
        ["a repeated configuration name"] = new(
            () => Configurations($"{ByDefault}, {ByDefault}"),
            @"^configurations\.json: configuration 'default' is listed twice"),
        ["a configuration that sets maxIterations"] = Fixed("maxIterations"),
        ["a configuration that sets maxNodesCreated"] = Fixed("maxNodesCreated"),
        ["a configuration that sets maxGroundSteps"] = Fixed("maxGroundSteps"),
        ["a strategy the port does not have"] = new(
            () => Options("""{ "strategy": "sideways" }"""),
            @"^configurations\.json: configuration 'other', option 'strategy': there is no strategy 'sideways'"),
        ["a strategy that is not a string"] = new(
            () => Options("""{ "strategy": 1 }"""),
            @"^configurations\.json: configuration 'other', option 'strategy' is not a string"),
        ["tied conditions beside forward"] = new(
            () => Options("""{ "strategy": "forward", "branchOverTiedConditions": true }"""),
            @"^configurations\.json: configuration 'other', option 'branchOverTiedConditions': only"),
        ["tied conditions with no strategy"] = new(
            () => Options("""{ "branchOverTiedConditions": true }"""),
            @"^configurations\.json: configuration 'other', option 'branchOverTiedConditions': only"),
        ["a configuration that sets timeoutMs"] = Fixed("timeoutMs"),
        ["a configuration that sets candidateOrdering"] = Fixed("candidateOrdering"),
        ["an option the port does not have"] = new(
            () => Options("""{ "searchDirection": "forward" }"""),
            @"^configurations\.json: configuration 'other', option 'searchDirection': this port"),
        ["a configuration with an unknown property"] = new(
            () => Configurations("""{ "name": "default", "options": {}, "note": "x" }"""),
            @"^configurations\.json: .*'note'"),
        ["a stray file at the top"] = new(() => Edit(Real(), "notes.txt", "x"), @"^notes\.txt: ", true),
        ["a stray file in a type folder"] = new(
            () => Edit(Real(), $"{Folder}/smith.goals", "x"), @"^borrow-and-return/smith\.goals: belongs to no world", true),
        ["a reference with no world"] = new(
            () => Edit(Real(), $"{Folder}/other.plain.reference.json", "{}"),
            @"^borrow-and-return/other\.plain\.reference\.json: belongs to no world", true),
        ["a host-strategy result with no world"] = new(
            () => Edit(Real(), $"{Folder}/other.plain.strategies.json", "{}"),
            @"^borrow-and-return/other\.plain\.strategies\.json: belongs to no world", true),
        ["a folder in a type folder"] = new(
            () =>
            {
                var snapshot = Real();
                return snapshot with { Folders = [snapshot.Folders[0] with { Folders = ["deep"] }] };
            },
            @"^borrow-and-return/deep/: ", true),
        ["a fixture with no world"] = new(() => Real() with { Folders = [] }, "holds no world"),
        ["a world that does not load"] = new(
            () => Edit(Real(), Plant, "nonsense("), @"^borrow-and-return/smith\.plain\.plant: does not load"),
        ["a world with no goal"] = new(
            () => Edit(Real(), Plant, "a.\n"), @"^borrow-and-return/smith\.plain\.plant: has no goal"),
        ["a world with an unnamed goal"] = new(
            () => Edit(Real(), Plant, "a.\n?- a.\n"), @"^borrow-and-return/smith\.plain\.plant: holds an unnamed goal"),
        ["a pool goal with two conditions"] = new(
            () => Edit(Real(), Plant, "a.\ng ?- a, b.\n"),
            @"^borrow-and-return/smith\.plain\.plant: pool goal 'g' does not have exactly one"),
        ["a variable in two pool goals"] = new(
            () => Edit(Real(), Plant, "a(x).\ng ?- a(?t).\nh ?- b(?t).\n"),
            @"^borrow-and-return/smith\.plain\.plant: variable '\?t' is in the pool goals 'g'"),
        ["a world without its reference"] = new(
            () => Edit(Real(), Reference, null), @"^borrow-and-return/smith\.plain\.reference\.json: is missing"),
        ["a reference of another world"] = new(
            () => Replaced(Reference, "\"smith\\.plain\"", "\"kitchen.plain\""),
            @"^borrow-and-return/smith\.plain\.reference\.json: 'world' is 'kitchen\.plain'"),
        ["a reference with an unknown property"] = new(
            () => Replaced(Reference, @"\{", """{ "note": 1,"""),
            @"^borrow-and-return/smith\.plain\.reference\.json: .*'note'"),
        ["an impossible goal with a least cost"] = new(
            () => Replaced(Reference, "\"answer\": \"impossible\"", "\"answer\": \"impossible\", \"leastCost\": 1"),
            @"^borrow-and-return/smith\.plain\.reference\.json: .*'leastCost'"),
        ["an unknown answer"] = new(
            () => Replaced(Reference, "\"impossible\"", "\"unknown\""),
            @"^borrow-and-return/smith\.plain\.reference\.json: .*answers 'unknown'"),
        ["a reference that lacks a measured goal"] = new(
            () => Replaced(Reference, "\n {4}\\{ \"goal\": [^\n]*\\},", ""),
            @"^borrow-and-return/smith\.plain\.reference\.json: does not hold one answer"),
        ["a world without its baseline"] = new(
            () => Edit(Real(), Baseline, null), @"^borrow-and-return/smith\.plain\.baseline\.json: is missing", true),
        ["a baseline of another world"] = new(
            () => Replaced(Baseline, "\"smith\\.plain\"", "\"kitchen.plain\""),
            @"^borrow-and-return/smith\.plain\.baseline\.json: 'world' is 'kitchen\.plain'", true),
        ["a baseline with an unknown property"] = new(
            () => Replaced(Baseline, @"\{", """{ "note": 1,"""),
            @"^borrow-and-return/smith\.plain\.baseline\.json: .*'note'", true),
        ["a baseline that lacks a recorded configuration"] = new(
            () => Options("{}"), @"baseline\.json: world 'smith\.plain' has no entry for configuration 'other'", true),
        ["a baseline entry for an unrecorded configuration"] = new(
            () => Replaced(Baseline, "\"default\": \\[", "\"other\": [],\n  \"default\": ["),
            @"baseline\.json: world 'smith\.plain' has an entry for configuration 'other'", true),
        ["a baseline goal the world does not measure"] = new(
            () => Replaced(Baseline, "\"default\": \\[", "\"default\": [\n    [\"nothing\"],"),
            """baseline\.json: .*\["nothing"\], which is not a measured goal""", true),
        ["a baseline goal listed twice"] = new(
            () => Replaced(Baseline, "(\n {4}\\[[^\n]*\\],)", "$1$1"), @"baseline\.json: .* twice", true),
    };

    private static Case Fixed(string option) => new(
        () => Options($$"""{ "{{option}}": 1 }"""),
        $@"^configurations\.json: configuration 'other', option '{option}': no configuration may");

    public static TheoryData<string> Names => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void AMalformedFile_FailsTheRunAndIsNamed(string name)
    {
        var (snapshot, fault, measurable) = Cases[name];

        var reading = Fixture.Read(snapshot());

        Assert.Contains(reading.Faults, found => Regex.IsMatch(found, fault));
        Assert.Equal(measurable, reading.Measurement is not null);
    }

    [Fact]
    public void TheWholeFixture_ReadsWithNoFault() =>
        Assert.Equal(24, Sound(Shell.ReadSnapshot(Shell.FixtureRoot)).Worlds.Length);

    [Fact]
    public void MeasuredGoals_AreEveryOneTwoOrThreeOfThePool()
    {
        Assert.Equal(
            ["0", "1", "2", "01", "02", "12", "012"],
            Fixture.Combinations(3).Select(positions => string.Concat(positions)));
        Assert.Equal(14, Fixture.Combinations(4).Count());
    }
}