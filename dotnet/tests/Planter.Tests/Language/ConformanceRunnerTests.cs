using Xunit;

namespace Planter.Tests.Language;

/// <summary>
/// The conformance runner itself: a malformed case fails the run rather than being skipped, and
/// an implementation that disagrees with a well-formed case fails it (fixtures/language/README.md,
/// "Malformed cases fail the run").
/// </summary>
public class ConformanceRunnerTests
{
    private const string HasAxe = """{ "functor": "hasAxe", "args": [] }""";

    private const string WellFormedLoad =
        """{ "name": "t", "description": "d", "expect": { "kind": "document", "facts": [ """ + HasAxe + """ ], "operators": [], "goals": [] } }""";

    /// <summary>Load cases that break the case format: (what, json, source, canonical).</summary>
    public static TheoryData<string, string, string, string?> MalformedLoadCases => new()
    {
        { "not JSON", """{ "name": "t", """, "hasAxe.\n", null },
        { "a name other than the file's", WellFormedLoad.Replace("\"t\"", "\"other\"", StringComparison.Ordinal), "hasAxe.\n", null },
        { "an unknown root property", WellFormedLoad.Replace("\"description\"", "\"notes\"", StringComparison.Ordinal), "hasAxe.\n", null },
        { "a description that is not a string", WellFormedLoad.Replace("\"d\"", "4", StringComparison.Ordinal), "hasAxe.\n", null },
        { "an unknown fact property", Doc("""[ { "functor": "hasAxe", "args": [], "note": "x" } ]"""), "hasAxe.\n", null },
        { "a missing required property", """{ "name": "t", "expect": { "kind": "document", "facts": [], "operators": [] } }""", "", null },
        { "a value of the wrong type", """{ "name": "t", "expect": { "kind": "document", "facts": {}, "operators": [], "goals": [] } }""", "", null },
        { "an unknown expectation kind", """{ "name": "t", "expect": { "kind": "text", "text": "" } }""", "", null },
        { "a term with two keys", Doc("""[ { "functor": "m", "args": [ { "string": "a", "long": "3" } ] } ]"""), "m(a).\n", null },
        { "a term with no key", Doc("""[ { "functor": "m", "args": [ {} ] } ]"""), "m(a).\n", null },
        { "an unknown term key", Doc("""[ { "functor": "m", "args": [ { "symbol": "a" } ] } ]"""), "m(a).\n", null },
        { "a long that is not a 64-bit integer", Doc("""[ { "functor": "m", "args": [ { "long": "9223372036854775808" } ] } ]"""), "m(1).\n", null },
        { "a renamedVariable in a load case", Doc(goals: """[ { "name": null, "conditions": [ { "functor": "m", "args": [ { "renamedVariable": "x" } ] } ] } ]"""), "?- m(?x).\n", null },
        { "a fact listed twice", Doc($"[ {HasAxe}, {HasAxe} ]"), "hasAxe.\n", null },
        { "a non-ground initial-state fact", Doc("""[ { "functor": "m", "args": [ { "variable": "x" } ] } ]"""), "m(a).\n", null },
        { "a canonical text identical to the source", WellFormedLoad, "hasAxe.\n", "hasAxe.\n" },
        { "a host cost in a load case", Doc(operators: """[ { "name": "Rest", "parameters": [], "cost": { "host": true }, "needs": [], "adds": [], "drops": [] } ]"""), "operator Rest.\n", null },
        { "a negative cost", Doc(operators: """[ { "name": "Rest", "parameters": [], "cost": -1, "needs": [], "adds": [], "drops": [] } ]"""), "operator Rest.\n", null },
        { "an unknown phase", Errors("lexical", """{ "kind": "unexpectedToken", "line": 1, "column": 1 }"""), ";", null },
        { "an unknown error kind", Errors("syntax", """{ "kind": "typo", "line": 1, "column": 1 }"""), ";", null },
        { "a kind of the other phase", Errors("syntax", """{ "kind": "unnamedGoal", "line": 1, "column": 1 }"""), "?- a.\n?- b.\n", null },
        { "a syntax case with two errors", Errors("syntax", """{ "kind": "unexpectedCharacter", "line": 1, "column": 1 }, { "kind": "unexpectedCharacter", "line": 1, "column": 2 }"""), ";;", null },
        { "a semantic case with no errors", Errors("semantic", ""), "?- a.\n?- b.\n", null },
        { "unsorted semantic errors", Errors("semantic", """{ "kind": "unnamedGoal", "line": 2, "column": 1 }, { "kind": "unnamedGoal", "line": 1, "column": 1 }"""), "?- a.\n?- b.\n", null },
        { "a column of zero", Errors("syntax", """{ "kind": "unexpectedCharacter", "line": 1, "column": 0 }"""), ";", null },
        { "an errors case with a canonical text", Errors("syntax", """{ "kind": "unexpectedCharacter", "line": 1, "column": 1 }"""), ";", "x.\n" },
        { "limits that are not an array", Limited("{}"), "", null },
        { "a limit without a key", Limited("""[ { "count": 1, "patterns": [] } ]"""), "", null },
        { "a limit with an unknown property", Limited("""[ { "count": 1, "key": [], "patterns": [], "per": [] } ]"""), "", null },
        { "a limit's count that is not an integer", Limited("""[ { "count": 1.5, "key": [], "patterns": [] } ]"""), "", null },
        { "an unknown relation", Compared(One, "="), "?- 1 < 1.\n", null },
        { "an operand that is not a number", Compared("""{ "string": "a" }"""), "?- 1 < 1.\n", null },
        { "a comparison of a variable no condition binds", Compared("""{ "variable": "x" }"""), "?- 1 < 1.\n", null },
        { "a sum of one operand", Compared(Sum("")), "?- 1 < 1.\n", null },
        { "an unknown sign", Compared(Sum("""{ "sign": "*", "operand": { "long": "1" } }""")), "?- 1 < 1.\n", null },
        { "a sum in a sum", Compared(Sum($$"""{ "sign": "+", "operand": {{Sum(PlusOne)}} }""")), "?- 1 < 1.\n", null },
        { "a sum in a fact", Doc($$"""[ { "functor": "n", "args": [ {{Sum(PlusOne)}} ] } ]"""), "n(2).\n", null },
    };

    private const string One = """{ "long": "1" }""";

    private const string PlusOne = """{ "sign": "+", "operand": { "long": "1" } }""";

    private static string Sum(string rest) => $$"""{ "sum": { "first": { "long": "1" }, "rest": [ {{rest}} ] } }""";

    // A load case whose one goal is the comparison left relation 1.
    private static string Compared(string left, string relation = "<") =>
        Doc(goals: $$"""[ { "name": null, "conditions": [], "comparisons": [ { "left": {{left}}, "relation": "{{relation}}", "right": { "long": "1" } } ] } ]""");

    private static string Limited(string limits) =>
        $$"""{ "name": "t", "expect": { "kind": "document", "facts": [], "limits": {{limits}}, "operators": [], "goals": [] } }""";

    [Fact]
    public void ACaseThatLeavesOutALimitOfTheText_Disagrees()
    {
        AssertDisagrees(() => ConformanceRunner.RunLoadCase("t", WellFormedLoad, "hasAxe.\n\nlimit 1 hasAxe.\n", null));
        AssertDisagrees(() => ConformanceRunner.RunLoadCase(
            "t", Limited("""[ { "count": 1, "key": [], "patterns": [] } ]"""), "limit 1 hasAxe.\n", null));
    }

    /// <summary>Write cases that break the case format: (what, json).</summary>
    public static TheoryData<string, string> MalformedWriteCases => new()
    {
        { "a document the API rejects", Write("""[ { "name": null, "conditions": [] }, { "name": null, "conditions": [] } ]""", """{ "kind": "text", "text": "" }""") },
        { "a functor the API rejects", """{ "name": "t", "document": { "facts": [ { "functor": " ", "args": [] } ], "operators": [], "goals": [] }, "expect": { "kind": "text", "text": "" } }""" },
        { "an unknown write error kind", Write("[]", """{ "kind": "writeError", "errorKind": "unwritableTypo" }""") },
        { "a host cost not written as true", """{ "name": "t", "document": { "facts": [], "operators": [ { "name": "Rest", "parameters": [], "cost": { "host": false }, "needs": [], "adds": [], "drops": [] } ], "goals": [] }, "expect": { "kind": "writeError", "errorKind": "unwritableCost" } }""" },
        { "an unknown expectation kind", Write("[]", """{ "kind": "document" }""") },
        { "an empty string the API rejects", Label("", """{ "kind": "text", "text": "" }""") },
        { "a blank string the API rejects", Label(" ", """{ "kind": "text", "text": "" }""") },
        { "the removed unwritableString kind", Write("[]", """{ "kind": "writeError", "errorKind": "unwritableString" }""") },
    };

    // A write case whose one fact is label(<value>); value is JSON string content.
    private static string Label(string value, string expect) =>
        $$"""{ "name": "t", "document": { "facts": [ { "functor": "label", "args": [ { "string": "{{value}}" } ] } ], "operators": [], "goals": [] }, "expect": {{expect}} }""";

    [Fact]
    public void AWellFormedCaseThatHolds_Passes()
    {
        ConformanceRunner.RunLoadCase("t", WellFormedLoad, "hasAxe.\n", null);
        ConformanceRunner.RunLoadCase("t", WellFormedLoad, "hasAxe. // tool\n", "hasAxe.\n");
        ConformanceRunner.RunLoadCase("t", Errors("semantic", """{ "kind": "unnamedGoal", "line": 1, "column": 1 }, { "kind": "unnamedGoal", "line": 2, "column": 1 }"""), "?- a.\n?- b.\n", null);
        ConformanceRunner.RunWriteCase("t", Write("""[ { "name": "home", "conditions": [ { "functor": "m", "args": [ { "renamedVariable": "x" } ] } ] } ]""", """{ "kind": "writeError", "errorKind": "unwritableVariable" }"""));
        ConformanceRunner.RunWriteCase("t", Write("[]", """{ "kind": "text", "text": "" }"""));
        ConformanceRunner.RunLoadCase("t", Compared(Sum(PlusOne)), "?- 1 + 1 < 1.\n", null);

        // Every string constant is writable; a line feed is written as \n.
        ConformanceRunner.RunWriteCase("t", Label("a\\nb", """{ "kind": "text", "text": "label(\"a\\nb\").\n" }"""));
    }

    [Theory]
    [MemberData(nameof(MalformedLoadCases))]
    public void AMalformedLoadCase_FailsTheRun(string what, string json, string source, string? canonical)
    {
        var failure = Assert.Throws<ConformanceException>(() => ConformanceRunner.RunLoadCase("t", json, source, canonical));

        Assert.True(failure.Message.StartsWith("malformed:", StringComparison.Ordinal), $"{what}: {failure.Message}");
    }

    [Theory]
    [MemberData(nameof(MalformedWriteCases))]
    public void AMalformedWriteCase_FailsTheRun(string what, string json)
    {
        var failure = Assert.Throws<ConformanceException>(() => ConformanceRunner.RunWriteCase("t", json));

        Assert.True(failure.Message.StartsWith("malformed:", StringComparison.Ordinal), $"{what}: {failure.Message}");
    }

    [Fact]
    public void AnImplementationThatDisagrees_FailsTheCase()
    {
        // The source holds a fact the expectation does not.
        AssertDisagrees(() => ConformanceRunner.RunLoadCase("t", Doc(), "hasAxe.\n", null));

        // The source is not canonical, and no canonical text says what writing gives.
        AssertDisagrees(() => ConformanceRunner.RunLoadCase("t", WellFormedLoad, "hasAxe. // tool\n", null));

        // The error is at column 1, not 2.
        AssertDisagrees(() => ConformanceRunner.RunLoadCase(
            "t", Errors("syntax", """{ "kind": "unexpectedCharacter", "line": 1, "column": 2 }"""), ";", null));

        // Loading succeeds where errors were expected.
        AssertDisagrees(() => ConformanceRunner.RunLoadCase(
            "t", Errors("syntax", """{ "kind": "unexpectedCharacter", "line": 1, "column": 1 }"""), "hasAxe.\n", null));

        // The written text differs.
        AssertDisagrees(() => ConformanceRunner.RunWriteCase("t", Write("[]", """{ "kind": "text", "text": "x.\n" }""")));
    }

    [Fact]
    public void Discovery_PairsCaseFilesAndNamesEveryOtherFile()
    {
        var root = Directory.CreateTempSubdirectory("planter-conformance-");
        try
        {
            var load = root.CreateSubdirectory("load").FullName;
            var write = root.CreateSubdirectory("write").FullName;
            string[] files =
            [
                Path.Combine(load, "a.json"), Path.Combine(load, "a.plant"), Path.Combine(load, "a.canonical.plant"),
                Path.Combine(load, "b.json"), Path.Combine(load, "c.plant"), Path.Combine(load, "d.canonical.plant"),
                Path.Combine(load, "notes.txt"), Path.Combine(write, "w.json"), Path.Combine(write, "w.plant"),
            ];
            foreach (var file in files)
            {
                File.WriteAllText(file, "");
            }

            var cases = ConformanceRunner.Discover(root.FullName);

            Assert.Equal(["a"], cases.Load);
            Assert.Equal(["w"], cases.Write);
            Assert.Collection(
                cases.Problems.Order(StringComparer.Ordinal),
                static problem => Assert.StartsWith("load/b.json:", problem, StringComparison.Ordinal),
                static problem => Assert.StartsWith("load/c.plant:", problem, StringComparison.Ordinal),
                static problem => Assert.StartsWith("load/d.canonical.plant:", problem, StringComparison.Ordinal),
                static problem => Assert.StartsWith("load/notes.txt:", problem, StringComparison.Ordinal),
                static problem => Assert.StartsWith("write/w.plant:", problem, StringComparison.Ordinal));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Discovery_ReportsAMissingCaseFolder()
    {
        var root = Directory.CreateTempSubdirectory("planter-conformance-");
        try
        {
            var cases = ConformanceRunner.Discover(root.FullName);

            Assert.Empty(cases.Load);
            Assert.Empty(cases.Write);
            Assert.Equal(2, cases.Problems.Length);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static void AssertDisagrees(Action run)
    {
        var failure = Assert.Throws<ConformanceException>(run);

        Assert.False(failure.Message.StartsWith("malformed:", StringComparison.Ordinal), failure.Message);
    }

    private static string Doc(string facts = "[]", string operators = "[]", string goals = "[]") =>
        $$"""{ "name": "t", "expect": { "kind": "document", "facts": {{facts}}, "operators": {{operators}}, "goals": {{goals}} } }""";

    private static string Errors(string phase, string errors) =>
        $$"""{ "name": "t", "expect": { "kind": "errors", "phase": "{{phase}}", "errors": [ {{errors}} ] } }""";

    private static string Write(string goals, string expect) =>
        $$"""{ "name": "t", "document": { "facts": [], "operators": [], "goals": {{goals}} }, "expect": {{expect}} }""";
}