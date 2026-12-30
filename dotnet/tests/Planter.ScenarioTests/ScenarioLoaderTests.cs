using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.ScenarioTests;

public class ScenarioLoaderTests
{
    [Fact]
    public void Parse_FullScenario_MapsFactsSchemasGoalOptionsAndExpectation()
    {
        const string json = """
            {
              "name": "full-example",
              "description": "The planner design's worked trace.",
              "facts": ["mature(oak3)", "mature(birch7)", "axeAvailable"],
              "schemas": [
                { "name": "GetAxe", "preconditions": ["axeAvailable"], "add": ["hasAxe"], "cost": 2 },
                { "name": "ChopLog", "parameters": ["?tree"],
                  "preconditions": ["mature(?tree)", "hasAxe"],
                  "add": ["log(?tree)", "felled(?tree)"], "delete": ["mature(?tree)"], "cost": 4 },
                { "name": "MakeFirewood", "parameters": ["?log"],
                  "preconditions": ["log(?log)"], "add": ["hasFirewood"], "cost": 1 }
              ],
              "goal": ["hasFirewood"],
              "options": { "strategy": "backward", "maxIterations": 10000 },
              "expect": { "kind": "plan", "steps": ["GetAxe", "ChopLog(oak3)", "MakeFirewood(oak3)"], "totalCost": 7 }
            }
            """;

        var scenario = ScenarioLoader.Parse("full-example.json", "full-example", json);

        Assert.Equal("full-example", scenario.Name);
        Assert.Equal("The planner design's worked trace.", scenario.Description);

        Assert.Equal(3, scenario.InitialState.Count);
        Assert.True(scenario.InitialState.Contains(new GroundFact("mature", Constant.Of("oak3"))));
        Assert.True(scenario.InitialState.Contains(new GroundFact("axeAvailable")));

        Assert.Equal(3, scenario.Schemas.Length);
        var getAxe = scenario.Schemas[0];
        Assert.Equal(
            new OperatorSchema("GetAxe", [], [new Fact("axeAvailable")], [new Fact("hasAxe")], []),
            getAxe);
        Assert.Equal(new StaticCost(new Cost(2)), getAxe.Cost);

        var chopLog = scenario.Schemas[1];
        Assert.Equal(
            new OperatorSchema(
                "ChopLog",
                [new Variable("tree")],
                [new Fact("mature", new Variable("tree")), new Fact("hasAxe")],
                [new Fact("log", new Variable("tree")), new Fact("felled", new Variable("tree"))],
                [new Fact("mature", new Variable("tree"))]),
            chopLog);
        Assert.Equal(new StaticCost(new Cost(4)), chopLog.Cost);

        Assert.Equal(Goal.Of(new Fact("hasFirewood")), scenario.Goal);

        Assert.Equal(10_000, scenario.Options.MaxIterations);
        Assert.Null(scenario.Options.Timeout);
        Assert.Null(scenario.Options.MaxPlanLength);

        var expectation = Assert.IsType<ExpectPlan>(scenario.Expectation);
        Assert.NotNull(expectation.Steps);
        Assert.Equal(
            new GroundFact[]
            {
                new("GetAxe"),
                new("ChopLog", Constant.Of("oak3")),
                new("MakeFirewood", Constant.Of("oak3")),
            },
            expectation.Steps!.Value);
        Assert.NotNull(expectation.TotalCost);
        Assert.Equal(7.0, expectation.TotalCost!.Value.Value);
        Assert.Null(expectation.Length);
        Assert.Null(expectation.MaxTotalCost);
    }

    [Fact]
    public void Parse_NoOptions_UsesLibraryDefaults()
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", MinimalScenario("alreadySatisfied"));

        var defaults = new PlannerOptions();
        Assert.Equal(defaults.MaxIterations, scenario.Options.MaxIterations);
        Assert.Equal(defaults.Timeout, scenario.Options.Timeout);
        Assert.Equal(defaults.MaxPlanLength, scenario.Options.MaxPlanLength);
    }

    [Fact]
    public void Parse_PartialOptions_DefaultsOmittedFields()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "options": { "strategy": "backward", "timeoutMs": 500 },
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        Assert.Equal(TimeSpan.FromMilliseconds(500), scenario.Options.Timeout);
        Assert.Equal(new PlannerOptions().MaxIterations, scenario.Options.MaxIterations);
        Assert.Null(scenario.Options.MaxPlanLength);
    }

    [Fact]
    public void Parse_PlanExpectation_PropertiesOnly_ReturnsExpectPlanWithoutSteps()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "options": { "strategy": "backward" },
              "expect": { "kind": "plan", "length": 3, "maxTotalCost": 10 }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var expectation = Assert.IsType<ExpectPlan>(scenario.Expectation);
        Assert.Null(expectation.Steps);
        Assert.Equal(3, expectation.Length);
        Assert.Null(expectation.TotalCost);
        Assert.NotNull(expectation.MaxTotalCost);
        Assert.Equal(10.0, expectation.MaxTotalCost!.Value.Value);
    }

    [Fact]
    public void Parse_AlreadySatisfiedExpectation_ReturnsExpectAlreadySatisfied()
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", MinimalScenario("alreadySatisfied"));

        Assert.IsType<ExpectAlreadySatisfied>(scenario.Expectation);
    }

    [Theory]
    [InlineData("searchExhausted", PlanningFailureKind.SearchExhausted)]
    [InlineData("iterationLimitReached", PlanningFailureKind.IterationLimitReached)]
    [InlineData("timeoutReached", PlanningFailureKind.TimeoutReached)]
    [InlineData("ungroundPlanStep", PlanningFailureKind.UngroundPlanStep)]
    public void Parse_FailureExpectation_MapsFailureKind(string failureKind, PlanningFailureKind expected)
    {
        var json = $$"""
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "options": { "strategy": "backward" },
              "expect": { "kind": "failure", "failureKind": "{{failureKind}}" }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var expectation = Assert.IsType<ExpectPlanningFailure>(scenario.Expectation);
        Assert.Equal(expected, expectation.FailureKind);
    }

    [Fact]
    public void Parse_UngroundPlanStepFailureExpectation_MapsUngroundedSchemaAndSymbol()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "options": { "strategy": "backward" },
              "expect": {
                "kind": "failure",
                "failureKind": "ungroundPlanStep",
                "ungroundedSchema": "Explore",
                "ungroundedSymbol": "?to"
              }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var expectation = Assert.IsType<ExpectPlanningFailure>(scenario.Expectation);
        Assert.Equal(PlanningFailureKind.UngroundPlanStep, expectation.FailureKind);
        Assert.Equal("Explore", expectation.UngroundedSchema);
        Assert.Equal("?to", expectation.UngroundedSymbol);
    }

    [Theory]
    [InlineData("searchExhausted")]
    [InlineData("iterationLimitReached")]
    [InlineData("timeoutReached")]
    public void Parse_UngroundedFieldsWithNonUngroundPlanStepFailureKind_Throws(string failureKind)
    {
        var json = $$"""
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "failure", "failureKind": "{{failureKind}}", "ungroundedSchema": "Explore" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("ungroundPlanStep", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_SchemaRejectionExpectation_MultipleKinds_ReturnsAllKindsInOrder()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "schemaRejection", "errorKinds": ["unboundEffectVariable", "unusedParameter"] }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var expectation = Assert.IsType<ExpectSchemaRejection>(scenario.Expectation);
        Assert.Equal(
            [SchemaValidationErrorKind.UnboundEffectVariable, SchemaValidationErrorKind.UnusedParameter],
            expectation.ErrorKinds);
    }

    [Fact]
    public void Parse_UnknownExpectationKind_Throws()
    {
        var json = MinimalScenario("somethingElse");

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("unknown expectation kind", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_NonGroundFactInFacts_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": ["mature(?tree)"],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("?tree", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_MalformedTermInFacts_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": ["f(g(x))"],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("fact", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_MalformedTermInGoal_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": ["f("],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("goal", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_MissingName_Throws()
    {
        const string json = """
            {
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("name", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_NameDoesNotMatchFilename_Throws()
    {
        var json = MinimalScenario("alreadySatisfied", name: "wrong-name");

        var exception = Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("expected-name.json", "expected-name", json));
        Assert.Contains("does not match", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_PlanExpectationWithNoFields_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "plan" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("requires at least one of", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_FailureExpectationMissingFailureKind_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "failure" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("failureKind", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_FailureExpectationUnknownFailureKind_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "failure", "failureKind": "cancelled" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("unknown failureKind", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_SchemaRejectionMissingErrorKinds_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "schemaRejection" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("errorKinds", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_SchemaRejectionEmptyErrorKinds_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "schemaRejection", "errorKinds": [] }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("errorKinds", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_SchemaRejectionUnknownErrorKind_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "schemaRejection", "errorKinds": ["totallyMadeUp"] }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("unknown errorKind", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_UnknownTopLevelProperty_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "alreadySatisfied" },
              "notAField": true
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("malformed JSON", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_UnknownNestedPropertyInExpect_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "plan", "step": ["GetAxe"] }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("malformed JSON", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_MalformedJsonSyntax_Throws()
    {
        const string json = """{ "name": "t", "facts": [""";

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("malformed JSON", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_SchemaMissingName_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "preconditions": ["axeAvailable"], "add": ["hasAxe"] } ],
              "goal": [],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("name", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_SchemaParameterNotVariable_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "name": "Foo", "parameters": ["tree"], "preconditions": [], "add": ["done"] } ],
              "goal": [],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("must be a '?variable'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_SchemaWithNegativeCost_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "name": "Foo", "preconditions": [], "add": ["done"], "cost": -1 } ],
              "goal": [],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("cost", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    // The cost charged for each argument: null stands for a value not yet known.
    private static double[] Charges(string costObjectBody, params Constant?[] arguments)
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", ScenarioWithCostObject(costObjectBody));
        var computed = Assert.IsType<ComputedCost>(scenario.Schemas[0].Cost);
        return arguments
            .Select(value => computed
                .Compute(new StepArguments([(new Variable("x"), Constant.Of("first")), (new Variable("t"), value)]), State.Empty)
                .Value)
            .ToArray();
    }

    private static string CostObjectError(string costObjectBody) =>
        Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioWithCostObject(costObjectBody))).Message;

    [Fact]
    public void Parse_ArgumentKnown_ChargesByWhetherTheArgumentIsKnown()
    {
        var charges = Charges(
            """ "fn": "argumentKnown", "parameter": "?t", "unknown": 1, "known": 5 """,
            null,
            Constant.Of("oak3"));

        Assert.Equal([1.0, 5.0], charges);
    }

    [Fact]
    public void Parse_ArgumentPrice_ChargesTheListedPriceAndOtherwiseTheOtherOne()
    {
        var charges = Charges(
            """
            "fn": "argumentPrice", "parameter": "?t",
            "prices": [["oak", 2], ["3", 4.5], ["true", 0]], "otherwise": 9
            """,
            null,
            Constant.Of("oak"),
            Constant.Of(3L),
            Constant.Of(true),
            Constant.Of("elm"));

        Assert.Equal([9.0, 2.0, 4.5, 0.0, 9.0], charges);
    }

    [Theory]
    [InlineData("?g")]
    [InlineData("?gg")]
    public void Parse_CostParameterThatTheSchemaDoesNotDeclare_Throws(string name)
    {
        // A variable of the goal is not enough.
        string[] bodies =
        [
            "\"fn\": \"argumentKnown\", \"unknown\": 1, \"known\": 5",
            "\"fn\": \"argumentPrice\", \"prices\": [], \"otherwise\": 5",
        ];
        foreach (var body in bodies)
        {
            var message = CostObjectError($"{body}, \"parameter\": \"{name}\"");

            Assert.Contains($"'{name}'", message, StringComparison.Ordinal);
            Assert.Contains("schema's parameters", message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("boundParameterCount")]
    [InlineData("goalVariableBound")]
    public void Parse_CostObjectUnknownFn_ThrowsNamingTheOffendingValue(string name)
    {
        var message = CostObjectError($"\"fn\": \"{name}\", \"parameter\": \"?t\", \"unknown\": 1, \"known\": 5");

        Assert.Contains("unknown cost function", message, StringComparison.Ordinal);
        Assert.Contains(name, message, StringComparison.Ordinal);
    }

    // An array carrying the cost object's values positionally is neither a number nor an object.
    // Pinned because Serde's derived struct deserialization accepts this shape, so the Rust runner
    // needed an explicit rejection to match this loader (Epic 12 Task 12).
    [Fact]
    public void Parse_CostAsArray_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "name": "Foo", "preconditions": [], "add": ["done"],
                "cost": ["argumentKnown", "?t", 1, 5] } ],
              "goal": [],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("'cost' must be a number or an object", exception.Message, StringComparison.Ordinal);
    }

    // Duplicate properties are rejected rather than last-wins, matching the Rust runner's serde
    // derive, both inside the hand-written cost converter and on serializer-bound DTOs.
    [Fact]
    public void Parse_CostObjectDuplicateProperty_Throws()
    {
        var message = CostObjectError(
            """ "fn": "argumentKnown", "fn": "other", "parameter": "?t", "unknown": 1, "known": 5 """);

        Assert.Contains("duplicate property 'fn'", message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_DuplicateTopLevelProperty_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "facts": ["done"],
              "schemas": [],
              "goal": [],
              "options": { "strategy": "backward" },
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("malformed JSON", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    // A number outside double's range, or a cost-object value of the wrong JSON type, must surface
    // as a ScenarioLoadException like every other malformed input — not as the FormatException /
    // InvalidOperationException Utf8JsonReader.GetDouble/GetString throw, which Parse would not wrap.
    [Fact]
    public void Parse_CostNumberOutOfRange_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "name": "Foo", "preconditions": [], "add": ["done"], "cost": 1e400 } ],
              "goal": [],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("'cost'", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"fn\": 1", "'fn'")]
    [InlineData("\"fn\": \"argumentKnown\", \"parameter\": \"?t\", \"unknown\": 1, \"known\": \"5\"", "'known'")]
    [InlineData("\"fn\": \"argumentKnown\", \"parameter\": \"?t\", \"unknown\": 1e400, \"known\": 5", "'unknown'")]
    [InlineData("\"fn\": \"argumentKnown\", \"parameter\": \"?t\", \"unknown\": 1, \"known\": 5, \"extra\": true", "malformed JSON")]
    [InlineData("\"parameter\": \"?t\"", "'fn' is required")]
    [InlineData("\"fn\": \"argumentKnown\", \"unknown\": 1, \"known\": 5", "'parameter' is required")]
    [InlineData("\"fn\": \"argumentKnown\", \"parameter\": \"?t\", \"known\": 5", "'unknown' is required")]
    [InlineData("\"fn\": \"argumentKnown\", \"parameter\": \"?t\", \"unknown\": 1", "'known' is required")]
    [InlineData("\"fn\": \"argumentPrice\", \"parameter\": \"?t\", \"otherwise\": 5", "'prices' is required")]
    [InlineData("\"fn\": \"argumentPrice\", \"parameter\": \"?t\", \"prices\": []", "'otherwise' is required")]
    [InlineData("\"fn\": \"argumentKnown\", \"parameter\": \"t\", \"unknown\": 1, \"known\": 5", "'?variable'")]
    [InlineData("\"fn\": \"argumentKnown\", \"parameter\": \"?t\", \"unknown\": -1, \"known\": 5", "'unknown' cost -1 is invalid")]
    [InlineData("\"fn\": \"argumentKnown\", \"parameter\": \"?t\", \"unknown\": 1, \"known\": -5", "'known' cost -5 is invalid")]
    public void Parse_CostObjectMalformed_ThrowsNamingTheField(string body, string expected)
    {
        Assert.Contains(expected, CostObjectError(body), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("argumentKnown", "prices", "[]")]
    [InlineData("argumentKnown", "otherwise", "1")]
    [InlineData("argumentPrice", "unknown", "1")]
    [InlineData("argumentPrice", "known", "1")]
    public void Parse_FieldOfTheOtherCostFunction_IsRejected(string function, string field, string value)
    {
        var fields = function == "argumentKnown"
            ? "\"unknown\": 1, \"known\": 5"
            : "\"prices\": [], \"otherwise\": 5";

        var message = CostObjectError($"\"fn\": \"{function}\", \"parameter\": \"?t\", {fields}, \"{field}\": {value}");

        Assert.Contains($"'{field}' is not a field of", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""["oak", 1], ["oak", 1]""", "lists 'oak' twice")]
    [InlineData("""["?t", 1]""", "must be a constant")]
    [InlineData("""["a, b", 1]""", "must be one term")]
    [InlineData("""["f(a)", 1]""", "not a valid term")]
    [InlineData("""["oak", -1]""", "'prices' cost -1 is invalid")]
    [InlineData("""["oak"]""", "malformed JSON")]
    [InlineData("""["oak", 1, 2]""", "malformed JSON")]
    public void Parse_PriceListThatIsNotConstantsEachListedOnce_IsRejected(string prices, string expected)
    {
        var message = CostObjectError(
            $"\"fn\": \"argumentPrice\", \"parameter\": \"?t\", \"prices\": [{prices}], \"otherwise\": 5");

        Assert.Contains(expected, message, StringComparison.Ordinal);
    }

    // Explicit null is treated as omitted for every optional field in this loader (System.Text.Json
    // never invokes CostDtoJsonConverter for a null token), so "cost": null means the default cost.
    [Fact]
    public void Parse_ExplicitNullCost_LoadsWithDefaultCost()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "name": "Foo", "preconditions": [], "add": ["done"], "cost": null } ],
              "goal": [],
              "options": { "strategy": "backward" },
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        Assert.Equal(new StaticCost(new Cost(1)), scenario.Schemas[0].Cost);
    }

    // The same null-as-omitted convention for a list field: "delete": null is an empty delete list.
    [Fact]
    public void Parse_ExplicitNullDelete_LoadsAsEmptyDeleteList()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "name": "Foo", "preconditions": [], "add": ["done"], "delete": null } ],
              "goal": [],
              "options": { "strategy": "backward" },
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        Assert.Empty(scenario.Schemas[0].DeleteList);
    }

    [Fact]
    public void Parse_NumericCost_StillParsesAsStaticUnchanged()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "name": "Foo", "preconditions": [], "add": ["done"], "cost": 3 } ],
              "goal": [],
              "options": { "strategy": "backward" },
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var cost = Assert.IsType<StaticCost>(scenario.Schemas[0].Cost);
        Assert.Equal(new Cost(3), cost.Value);
    }

    /// <summary>
    /// Builds a scenario with a cost-function schema, substituting <paramref name="costObjectBody"/>
    /// (a raw JSON fragment) into the cost object so a case can add or omit exactly one property.
    /// </summary>
    private static string ScenarioWithCostObject(string costObjectBody) =>
        $$"""
        {
          "name": "t",
          "facts": [],
          "schemas": [ { "name": "Foo", "parameters": ["?x", "?t"], "preconditions": [], "add": ["log(?x)"],
            "cost": { {{costObjectBody}} } } ],
          "goal": ["log(?g)"],
          "options": { "strategy": "backward" },
          "expect": { "kind": "alreadySatisfied" }
        }
        """;

    [Fact]
    public void Parse_ExpectStepsWithNonGroundStep_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "plan", "steps": ["ChopLog(?tree)"] }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("expect.steps", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_ReadsFileFromDisk_UsesFilenameAsExpectedName()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "on-disk.json");
            File.WriteAllText(path, MinimalScenario("alreadySatisfied", name: "on-disk"));

            var scenario = ScenarioLoader.Load(path);

            Assert.Equal("on-disk", scenario.Name);
            Assert.IsType<ExpectAlreadySatisfied>(scenario.Expectation);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Load_NameDoesNotMatchFilename_Throws()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "on-disk.json");
            File.WriteAllText(path, MinimalScenario("alreadySatisfied", name: "different-name"));

            var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Load(path));
            Assert.Contains("does not match", exception.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static string MinimalScenario(string expectKind, string name = "t") =>
        $$"""
        {
          "name": "{{name}}",
          "facts": [],
          "schemas": [],
          "goal": [],
          "options": { "strategy": "backward" },
          "expect": { "kind": "{{expectKind}}" }
        }
        """;

    // ========================================================================
    // Task 16, Task 2: nodesExpanded loader rejection (corpus/FORMAT.md, "Optional node-count pin")
    // ========================================================================

    [Fact]
    public void Parse_NonIntegerNodesExpanded_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "plan", "length": 0, "nodesExpanded": 4.5 }
            }
            """;

        Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
    }

    [Fact]
    public void Parse_NegativeNodesExpanded_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "plan", "length": 0, "nodesExpanded": -1 }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("must be non-negative", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_NodesExpandedOnAlreadySatisfied_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "alreadySatisfied", "nodesExpanded": 0 }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("not meaningful alongside expect.kind 'alreadySatisfied'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_NodesExpandedOnSchemaRejection_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": {
                "kind": "schemaRejection",
                "errorKinds": ["unboundEffectVariable"],
                "nodesExpanded": 3
              }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("not meaningful alongside expect.kind 'schemaRejection'", exception.Message, StringComparison.Ordinal);
    }

    // ========================================================================
    // maxNodesCreated and nodeLimitReached (openspec change created-node-limit,
    // specs/scenario-corpus, "The format expresses the created-node limit")
    // ========================================================================

    private static string ScenarioWithOptions(string options) => ScenarioWithStrategy("backward", options);

    // A scenario that names the strategy and also sets the raw JSON fragment options.
    private static string ScenarioWithStrategy(string strategy, string options) =>
        ScenarioWithRawOptions($"\"strategy\": \"{strategy}\"{(options.Length == 0 ? "" : ", ")}{options}");

    private static string ScenarioWithRawOptions(string options) =>
        $$"""
        {
          "name": "t",
          "facts": [],
          "schemas": [],
          "goal": [],
          "options": { {{options}} },
          "expect": { "kind": "alreadySatisfied" }
        }
        """;

    // Strategies (specs/scenario-corpus, "Every scenario names its strategy")

    [Theory]
    [InlineData("forward")]
    [InlineData("forwardFast")]
    [InlineData("backward")]
    public void Parse_Strategy_IsTheOneTheScenarioPlansWith(string name)
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", ScenarioWithStrategy(name, ""));

        Assert.Equal(name, scenario.Options.Strategy.Name);
    }

    [Theory]
    [InlineData("", "'options.strategy' is required")]
    [InlineData("\"strategy\": null", "'options.strategy' is required")]
    [InlineData("\"maxIterations\": 5", "'options.strategy' is required")]
    [InlineData("\"strategy\": \"Forward\"", "unknown strategy 'Forward'")]
    [InlineData("\"strategy\": \"sideways\"", "unknown strategy 'sideways'")]
    [InlineData("\"strategy\": 1", "malformed JSON")]
    public void Parse_ScenarioThatPlansWithoutAKnownStrategy_IsRejected(string options, string expected)
    {
        var exception = Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioWithRawOptions(options)));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("backward", "maxGroundSteps", "5")]
    [InlineData("forward", "maxSelectionRevisits", "5")]
    [InlineData("forward", "branchOverTiedConditions", "true")]
    [InlineData("forwardFast", "maxSelectionRevisits", "5")]
    [InlineData("forwardFast", "branchOverTiedConditions", "false")]
    public void Parse_OptionTheStrategyDoesNotRead_IsRejectedNamingBoth(string strategy, string option, string value)
    {
        var exception = Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioWithStrategy(strategy, $"\"{option}\": {value}")));

        Assert.Contains(option, exception.Message, StringComparison.Ordinal);
        Assert.Contains($"'{strategy}'", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", 500_000)]
    [InlineData("\"maxGroundSteps\": 0", 0)]
    [InlineData("\"maxGroundSteps\": 7", 7)]
    public void Parse_MaxGroundSteps_IsHonouredAndDefaultsToTheLibraryDefault(string options, int expected)
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", ScenarioWithStrategy("forward", options));

        Assert.Equal(expected, scenario.Options.MaxGroundSteps);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("1.5")]
    public void Parse_MaxGroundStepsNotAWholeNumberOfZeroOrMore_Throws(string raw)
    {
        var json = ScenarioWithStrategy("forward", $"\"maxGroundSteps\": {raw}");

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));

        Assert.Contains("maxGroundSteps", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ApplyOptions_ATraceCaseCannotNameAStrategy()
    {
        var exception = Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.ApplyOptions(
                "case.json", new PlannerOptions(), new ScenarioLoader.OptionsDto { Strategy = "backward" }));

        Assert.Contains("options.strategy", exception.Message, StringComparison.Ordinal);
    }

    // A forward scenario that expects the failure kind, with the raw JSON fragment extra after it.
    private static string ScenarioExpectingFailure(string failureKind, string extra) =>
        $$"""
        {
          "name": "t",
          "options": { "strategy": "forward" },
          "expect": { "kind": "failure", "failureKind": "{{failureKind}}" {{extra}} }
        }
        """;

    [Theory]
    [InlineData(""", "refusedOperator": "Teleport", "refusedParameter": "?to" """, "Teleport", "?to")]
    [InlineData(""", "refusedOperator": "Teleport" """, "Teleport", null)]
    [InlineData(""", "refusedGoal": true """, null, null)]
    public void Parse_Refusal_NamesAnOperatorAParameterOrTheGoal(string fields, string? name, string? parameter)
    {
        var json = ScenarioExpectingFailure("strategyCannotHandleModel", fields);

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var expectation = Assert.IsType<ExpectPlanningFailure>(scenario.Expectation);
        Assert.Equal(PlanningFailureKind.StrategyCannotHandleModel, expectation.FailureKind);
        ExpectedRefusal expected = parameter is null
            ? new NumbersRefusal(name)
            : new ParameterRefusal(name!, parameter);
        Assert.Equal(expected, expectation.Refusal);
    }

    [Theory]
    [InlineData("strategyCannotHandleModel", "")]
    [InlineData("strategyCannotHandleModel", """, "refusedParameter": "?to" """)]
    [InlineData("strategyCannotHandleModel", """, "refusedOperator": "Teleport", "refusedGoal": true """)]
    [InlineData("strategyCannotHandleModel", """, "refusedParameter": "?to", "refusedGoal": true """)]
    [InlineData("strategyCannotHandleModel", """, "refusedGoal": false """)]
    [InlineData("searchExhausted", """, "refusedOperator": "Teleport", "refusedParameter": "?to" """)]
    [InlineData("searchExhausted", """, "refusedGoal": true """)]
    [InlineData("groundStepLimitReached", """, "refusedOperator": "Teleport" """)]
    public void Parse_RefusalFieldsMissingOrMisplaced_AreRejected(string failureKind, string extra)
    {
        var exception = Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioExpectingFailure(failureKind, extra)));

        Assert.Contains("refusedOperator", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Scenario "Option honoured".</summary>
    [Fact]
    public void Parse_OptionHonoured_MaxNodesCreated243()
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxNodesCreated\": 243"));

        Assert.Equal(243, scenario.Options.MaxNodesCreated);

        // Only that option moved.
        var defaults = new PlannerOptions();
        Assert.Equal(defaults.MaxIterations, scenario.Options.MaxIterations);
        Assert.Equal(defaults.Timeout, scenario.Options.Timeout);
        Assert.Equal(defaults.MaxPlanLength, scenario.Options.MaxPlanLength);
    }

    [Fact]
    public void Parse_OptionOmitted_MaxNodesCreatedUsesTheLibraryDefault()
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", MinimalScenario("alreadySatisfied"));

        Assert.Equal(new PlannerOptions().MaxNodesCreated, scenario.Options.MaxNodesCreated);
        Assert.Equal(200_000, scenario.Options.MaxNodesCreated);

        // An options object that sets something else leaves the limit at its default too.
        var other = ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxIterations\": 5"));
        Assert.Equal(200_000, other.Options.MaxNodesCreated);
    }

    [Fact]
    public void Parse_ZeroMaxNodesCreated_IsAcceptedAsALimitOfZero()
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxNodesCreated\": 0"));

        Assert.Equal(0, scenario.Options.MaxNodesCreated);
    }

    /// <summary>Scenario "Malformed limit rejected loudly", negative.</summary>
    [Fact]
    public void Parse_MalformedLimit_NegativeMaxNodesCreated_Throws()
    {
        var exception = Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxNodesCreated\": -1")));

        Assert.Contains("options.maxNodesCreated", exception.Message, StringComparison.Ordinal);
        Assert.Contains("-1", exception.Message, StringComparison.Ordinal);
        Assert.Contains("non-negative", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Scenario "Malformed limit rejected loudly", fraction.</summary>
    [Fact]
    public void Parse_MalformedLimit_FractionalMaxNodesCreated_Throws()
    {
        Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxNodesCreated\": 243.5")));
    }

    [Theory]
    [InlineData("\"many\"")]
    [InlineData("true")]
    [InlineData("[1]")]
    public void Parse_MalformedLimit_NonNumericMaxNodesCreated_Throws(string raw)
    {
        Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions($"\"maxNodesCreated\": {raw}")));
    }

    [Fact]
    public void Parse_MaxNodesCreatedBeyondAnInt_Throws()
    {
        Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxNodesCreated\": 3000000000")));
    }

    // maxSelectionRevisits (openspec change revisit-condition-selection, specs/scenario-corpus,
    // "The corpus can pin the selection-revisit bound").

    [Fact]
    public void Parse_MaxSelectionRevisits_IsHonouredAndDefaultsToTheLibraryDefault()
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxSelectionRevisits\": 0"));
        Assert.Equal(0, Assert.IsType<BackwardStrategy>(scenario.Options.Strategy).MaxSelectionRevisits);

        var other = ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxIterations\": 5"));
        Assert.Equal(PlanningStrategy.Backward, other.Options.Strategy);
    }

    [Fact]
    public void Parse_NegativeMaxSelectionRevisits_Throws()
    {
        var exception = Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxSelectionRevisits\": -1")));

        Assert.Contains("options.maxSelectionRevisits", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("\"1\"")]
    public void Parse_MaxSelectionRevisitsNotAWholeNumber_Throws(string raw)
    {
        Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions($"\"maxSelectionRevisits\": {raw}")));
    }

    /// <summary>Scenario "Failure kind expected".</summary>
    [Fact]
    public void Parse_FailureKindNodeLimitReached_Loads()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "options": { "strategy": "backward", "maxNodesCreated": 243 },
              "expect": { "kind": "failure", "failureKind": "nodeLimitReached", "nodesExpanded": 1 }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var expectation = Assert.IsType<ExpectPlanningFailure>(scenario.Expectation);
        Assert.Equal(PlanningFailureKind.NodeLimitReached, expectation.FailureKind);
        Assert.Equal(1, expectation.NodesExpanded);
    }

    /// <summary><c>ungroundedSymbol</c> is only meaningful with <c>ungroundPlanStep</c>.</summary>
    [Fact]
    public void Parse_NodeLimitReachedWithAnUngroundedField_IsRejectedLikeAnyOtherKind()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "failure", "failureKind": "nodeLimitReached", "ungroundedSymbol": "?to" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("ungroundedSymbol", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NodeLimitReached")]
    [InlineData("nodeLimit")]
    [InlineData("nodesCreatedLimitReached")]
    public void Parse_FailureKindNodeLimitSpelledDifferently_IsRejected(string raw)
    {
        var json = $$"""
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "failure", "failureKind": "{{raw}}" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("unknown failureKind", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The search-trace fixtures take their options through <see cref="ScenarioLoader.ApplyOptions"/>,
    /// with the scenario's own options under them.
    /// </summary>
    [Fact]
    public void ApplyOptions_ACaseCanOverrideMaxNodesCreated_AndANegativeOneFailsLoudly()
    {
        var scenario = ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxNodesCreated\": 243"));

        var overridden = ScenarioLoader.ApplyOptions("case.json", scenario.Options, new ScenarioLoader.OptionsDto { MaxNodesCreated = 4 });
        Assert.Equal(4, overridden.MaxNodesCreated);

        var untouched = ScenarioLoader.ApplyOptions("case.json", scenario.Options, new ScenarioLoader.OptionsDto { MaxIterations = 9 });
        Assert.Equal(243, untouched.MaxNodesCreated);
        Assert.Equal(9, untouched.MaxIterations);

        var exception = Assert.Throws<ScenarioLoadException>(
            () => ScenarioLoader.ApplyOptions("case.json", scenario.Options, new ScenarioLoader.OptionsDto { MaxNodesCreated = -4 }));
        Assert.Contains("case.json", exception.Message, StringComparison.Ordinal);
        Assert.Contains("options.maxNodesCreated", exception.Message, StringComparison.Ordinal);
    }

    // --- Comparisons and sums -------------------------------------------------------------------

    // A scenario with one operator, whose lists and the goal are given as JSON arrays.
    private static string NumericScenario(string preconditions, string add, string delete, string goal) =>
        $$"""
        {
          "name": "t",
          "facts": ["hp(goblin, 7)"],
          "schemas": [{ "name": "Shoot", "parameters": ["?e"], "preconditions": {{preconditions}},
                        "add": {{add}}, "delete": {{delete}} }],
          "goal": {{goal}},
          "options": { "strategy": "forward" },
          "expect": { "kind": "failure", "failureKind": "searchExhausted" }
        }
        """;

    private static string[] Written<T>(IEnumerable<T> items) => [.. items.Select(static item => item!.ToString()!)];

    [Fact]
    public void Parse_ComparisonsAndSums_AreReadAsTheyAreWritten()
    {
        var json = NumericScenario(
            """["?a >= 1", "hp(?e, ?h)", "?h+2.5<?a - -1", "ammo(?a)"]""",
            """["hp(?e, ?h - 3)", "ammo(?a-1)", "seen(?e, -3)", "log( ?a +1 , 2 - 3 -4 )"]""",
            """["hp(?e, ?h)"]""",
            """["?h <= -5", "hp(goblin, ?h)", " ?h>-9 "]""");

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var shoot = scenario.Schemas[0];
        Assert.Equal(["hp(?e, ?h)", "ammo(?a)"], Written(shoot.Preconditions));
        Assert.Equal(["?a >= 1", "?h + 2.5 < ?a - -1"], Written(shoot.Comparisons));
        Assert.Equal(
            ["hp(?e, ?h - 3)", "ammo(?a - 1)", "seen(?e, -3)", "log(?a + 1, 2 - 3 - 4)"],
            Written(shoot.AddList));
        Assert.Equal(["hp(goblin, ?h)"], Written(scenario.Goal.Conditions));
        Assert.Equal(["?h <= -5", "?h > -9"], Written(scenario.Goal.Comparisons));
    }

    private const string Needs = """["hp(?e, ?h)"]""";

    [Theory]
    [InlineData("""["hp(?e, ?h - 1)"]""", "[]", "[]", "[]", "hp(?e, ?h - 1)")]
    [InlineData(Needs, """["?h > 1"]""", "[]", "[]", "?h > 1")]
    [InlineData(Needs, """["hp(?e, ?h > 1)"]""", "[]", "[]", "?h > 1")]
    [InlineData(Needs, "[]", """["hp(?e, ?h - 1)"]""", "[]", "hp(?e, ?h - 1)")]
    [InlineData(Needs, "[]", """["?h > 1"]""", "[]", "?h > 1")]
    [InlineData(Needs, "[]", "[]", """["hp(goblin, 7 - 1)"]""", "7 - 1")]
    // Malformed.
    [InlineData(Needs, """["hp(?e, ?h - )"]""", "[]", "[]", "?h - ")]
    [InlineData(Needs, """["hp(?e, ?h - none)"]""", "[]", "[]", "none")]
    [InlineData(Needs, """["hp(?e, none - 1)"]""", "[]", "[]", "none - 1")]
    [InlineData("""["?h"]""", "[]", "[]", "[]", "?h")]
    [InlineData("""["?h = 1"]""", "[]", "[]", "[]", "?h = 1")]
    [InlineData("""["?h > 1 > 0"]""", "[]", "[]", "[]", "?h > 1 > 0")]
    [InlineData("""["?h > none"]""", "[]", "[]", "[]", "?h > none")]
    // Nothing gives the variable a value.
    [InlineData(Needs, "[]", "[]", """["hp(goblin, ?h)", "?x > 1"]""", "?x")]
    public void Parse_AComparisonOrASumInTheWrongPlace_IsRejected(
        string preconditions, string add, string delete, string goal, string named)
    {
        var json = NumericScenario(preconditions, add, delete, goal);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));

        Assert.Contains(named, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "name": "t", "facts": ["hp(goblin, 10 - 3)"] }""")]
    [InlineData("""{ "name": "t", "limits": [{ "count": 1, "patterns": ["hp(?u, 1 + 1)"] }] }""")]
    public void Parse_ASumInAFactOrALimit_IsRejected(string json)
    {
        Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
    }
}