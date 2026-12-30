using System.Linq;

using Planter.Operators;
using Planter.Planning;

using Xunit;

namespace Planter.ScenarioTests;

/// <summary>Limits in a scenario file (corpus/FORMAT.md, "Limit shape"): what loads and what is rejected.</summary>
public class ScenarioLoaderLimitTests
{
    private const string OnePlace = """{ "count": 1, "patterns": ["at(robot, ?room)"] }""";

    private static string WithLimits(string limits, string expect) =>
        $$"""
        { "name": "t", "limits": [{{limits}}], "options": { "strategy": "backward" },
          "expect": { {{expect}} } }
        """;

    private static Scenario Parse(string limits, string expect) =>
        ScenarioLoader.Parse("t.json", "t", WithLimits(limits, expect));

    private static string Error(string limits, string expect) =>
        Assert.Throws<ScenarioLoadException>(() => Parse(limits, expect)).Message;

    [Fact]
    public void LimitsAreReadWithTheirKeyAndPatterns()
    {
        var scenario = Parse(
            """
            { "count": 2, "key": ["?item"], "patterns": ["in(?item, ?room)", "holding(?item)"] },
            { "count": 1, "key": null, "patterns": ["handEmpty"] }
            """,
            """ "kind": "alreadySatisfied" """);

        Assert.Equal(
            ["limit 2 per ?item in(?item, ?room), holding(?item)", "limit 1 handEmpty"],
            scenario.Limits.Select(static limit => limit.ToString()));
    }

    // Registration judges them, so that a scenario can expect the rejection.
    [Fact]
    public void AMalformedLimitLoadsAsData()
    {
        var scenario = Parse(
            """{ "count": 0 }""",
            """ "kind": "schemaRejection", "errorKinds": ["limitCountOutOfRange", "limitWithoutPattern"] """);

        Assert.Equal(
            [SchemaValidationErrorKind.LimitCountOutOfRange, SchemaValidationErrorKind.LimitWithoutPattern],
            scenario.Register().Error.Select(static error => error.Kind));
    }

    [Theory]
    [InlineData("null", "limit entry is null")]
    [InlineData("""{ "patterns": ["a"] }""", "missing its 'count'")]
    [InlineData("""{ "count": -1, "patterns": ["a"] }""", "not -1")]
    [InlineData("""{ "count": 2147483648, "patterns": ["a"] }""", "not 2147483648")]
    [InlineData("""{ "count": 1.5, "patterns": ["a"] }""", "malformed JSON")]
    [InlineData("""{ "count": 1, "pattern": ["a"] }""", "malformed JSON")]
    [InlineData("""{ "count": 1, "key": ["item"], "patterns": ["a"] }""", "must be a '?variable'")]
    [InlineData("""{ "count": 1, "patterns": ["a("] }""", "limit pattern")]
    public void ALimitThatIsNotDataIsRejected(string limit, string expected) =>
        Assert.Contains(expected, Error(limit, """ "kind": "alreadySatisfied" """), StringComparison.Ordinal);

    [Fact]
    public void ABrokenLimitExpectationKeepsItsPositions()
    {
        var scenario = Parse(
            OnePlace,
            """ "kind": "failure", "failureKind": "limitBroken", "brokenLimit": 0, "brokenAtStep": 2 """);

        var expectation = Assert.IsType<ExpectPlanningFailure>(scenario.Expectation);
        Assert.Equal(PlanningFailureKind.LimitBroken, expectation.FailureKind);
        Assert.Equal((0, 2), (expectation.BrokenLimit, expectation.BrokenAtStep));
    }

    [Theory]
    [InlineData(""" "failureKind": "limitBroken" """, "is required")]
    [InlineData(""" "failureKind": "limitBroken", "brokenLimit": 1 """, "not the position of a limit")]
    [InlineData(""" "failureKind": "limitBroken", "brokenLimit": -1 """, "non-negative")]
    [InlineData(""" "failureKind": "limitBroken", "brokenLimit": 0, "brokenAtStep": -1 """, "non-negative")]
    [InlineData(""" "failureKind": "timeoutReached", "brokenLimit": 0 """, "'brokenLimit' is only meaningful")]
    [InlineData(
        """ "failureKind": "searchExhausted", "brokenLimit": 0, "brokenAtStep": 0 """,
        "'brokenAtStep' is only meaningful")]
    public void ABrokenLimitExpectationOutOfPlaceIsRejected(string expect, string expected) =>
        Assert.Contains(expected, Error(OnePlace, $""" "kind": "failure", {expect} """), StringComparison.Ordinal);
}