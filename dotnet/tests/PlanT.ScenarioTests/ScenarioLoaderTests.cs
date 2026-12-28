using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.States;
using PlanT.Terms;
using PlanT.Unification;

using Xunit;

namespace PlanT.ScenarioTests;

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
              "options": { "maxIterations": 10000 },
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
              "options": { "timeoutMs": 500 },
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

    [Fact]
    public void Parse_CostObject_ParsesIntoComputedCostResolvingBoundAndUnbound()
    {
        var json = ScenarioWithCostObject(
            """ "fn": "goalVariableBound", "variable": "?g", "unbound": 1, "bound": 5 """);

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var foo = scenario.Schemas[0];
        var computed = Assert.IsType<ComputedCost>(foo.Cost);

        var state = State.Empty;
        var g = new Variable("g");

        // ?g unbound (the regress-time case): returns 'unbound'.
        var unboundCost = computed.Compute(Substitution.Empty, state);
        Assert.Equal(new Cost(1), unboundCost);

        // ?g resolved to a constant (the extraction-time case): returns 'bound'.
        var bound = Unifier.Unify(g, Constant.Of("oak3"), Substitution.Empty);
        Assert.NotNull(bound);
        var boundCost = computed.Compute(bound!, state);
        Assert.Equal(new Cost(5), boundCost);
    }

    [Fact]
    public void Parse_CostObjectUnknownFn_ThrowsNamingTheOffendingValue()
    {
        var json = ScenarioWithCostObject(
            """ "fn": "boundParameterCount", "variable": "?g", "unbound": 1, "bound": 5 """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("unknown", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("boundParameterCount", exception.Message, StringComparison.Ordinal);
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
                "cost": ["goalVariableBound", "?g", 1, 5] } ],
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
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "name": "Foo", "parameters": ["?x"], "preconditions": [], "add": ["log(?x)"],
                "cost": { "fn": "goalVariableBound", "fn": "other", "variable": "?g", "unbound": 1, "bound": 5 } } ],
              "goal": ["log(?g)"],
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("duplicate property 'fn'", exception.Message, StringComparison.Ordinal);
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
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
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

    [Fact]
    public void Parse_CostObjectFnNotString_Throws()
    {
        var json = ScenarioWithCostObject(""" "fn": 1, "variable": "?g", "unbound": 1, "bound": 5 """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("'fn'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_CostObjectBoundNotNumber_Throws()
    {
        var json = ScenarioWithCostObject(""" "fn": "goalVariableBound", "variable": "?g", "unbound": 1, "bound": "5" """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("'bound'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_CostObjectUnboundOutOfRange_Throws()
    {
        var json = ScenarioWithCostObject(""" "fn": "goalVariableBound", "variable": "?g", "unbound": 1e400, "bound": 5 """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("'unbound'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_ExpectTotalCostOutOfRange_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [],
              "goal": [],
              "expect": { "kind": "plan", "totalCost": 1e400 }
            }
            """;

        Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
    }

    [Fact]
    public void Parse_CostObjectExtraProperty_Throws()
    {
        var json = ScenarioWithCostObject(
            """ "fn": "goalVariableBound", "variable": "?g", "unbound": 1, "bound": 5, "extra": true """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("malformed JSON", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_CostObjectMissingVariable_Throws()
    {
        var json = ScenarioWithCostObject(""" "fn": "goalVariableBound", "unbound": 1, "bound": 5 """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("variable", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_CostObjectMissingUnbound_Throws()
    {
        var json = ScenarioWithCostObject(""" "fn": "goalVariableBound", "variable": "?g", "bound": 5 """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("unbound", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_CostObjectMissingBound_Throws()
    {
        var json = ScenarioWithCostObject(""" "fn": "goalVariableBound", "variable": "?g", "unbound": 1 """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("'bound'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_CostObjectVariableNotAVariableToken_Throws()
    {
        var json = ScenarioWithCostObject(
            """ "fn": "goalVariableBound", "variable": "g", "unbound": 1, "bound": 5 """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("'?variable'", exception.Message, StringComparison.Ordinal);
    }

    // A goalVariableBound variable that occurs in no goal condition (a typo like "?gg") can never be
    // bound in either evaluation phase, so the function would silently always return 'unbound'.
    [Fact]
    public void Parse_CostObjectVariableNotInGoal_Throws()
    {
        const string json = """
            {
              "name": "t",
              "facts": [],
              "schemas": [ { "name": "Foo", "parameters": ["?x"], "preconditions": [], "add": ["log(?x)"],
                "cost": { "fn": "goalVariableBound", "variable": "?gg", "unbound": 1, "bound": 5 } } ],
              "goal": ["log(?g)"],
              "expect": { "kind": "plan", "length": 1 }
            }
            """;

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("'?gg'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("goal variable", exception.Message, StringComparison.Ordinal);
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
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        Assert.Empty(scenario.Schemas[0].DeleteList);
    }

    [Fact]
    public void Parse_CostObjectNegativeUnbound_Throws()
    {
        var json = ScenarioWithCostObject(
            """ "fn": "goalVariableBound", "variable": "?g", "unbound": -1, "bound": 5 """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("unbound cost", exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_CostObjectNegativeBound_Throws()
    {
        var json = ScenarioWithCostObject(
            """ "fn": "goalVariableBound", "variable": "?g", "unbound": 1, "bound": -5 """);

        var exception = Assert.Throws<ScenarioLoadException>(() => ScenarioLoader.Parse("t.json", "t", json));
        Assert.Contains("bound cost", exception.Message, StringComparison.OrdinalIgnoreCase);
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
              "expect": { "kind": "alreadySatisfied" }
            }
            """;

        var scenario = ScenarioLoader.Parse("t.json", "t", json);

        var cost = Assert.IsType<StaticCost>(scenario.Schemas[0].Cost);
        Assert.Equal(new Cost(3), cost.Value);
    }

    /// <summary>
    /// Builds a <c>{ "fn": "goalVariableBound", ... }</c> schema cost scenario, substituting
    /// <paramref name="costObjectBody"/> (a raw JSON fragment) into the cost object so the
    /// negative cases above can each add or omit exactly one property.
    /// </summary>
    private static string ScenarioWithCostObject(string costObjectBody) =>
        $$"""
        {
          "name": "t",
          "facts": [],
          "schemas": [ { "name": "Foo", "parameters": ["?x"], "preconditions": [], "add": ["log(?x)"],
            "cost": { {{costObjectBody}} } } ],
          "goal": ["log(?g)"],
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

    private static string ScenarioWithOptions(string options) =>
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
        Assert.Equal(0, scenario.Options.MaxSelectionRevisits);

        var other = ScenarioLoader.Parse("t.json", "t", ScenarioWithOptions("\"maxIterations\": 5"));
        Assert.Equal(new PlannerOptions().MaxSelectionRevisits, other.Options.MaxSelectionRevisits);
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
              "options": { "maxNodesCreated": 243 },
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
}