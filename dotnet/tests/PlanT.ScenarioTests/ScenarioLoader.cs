using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.States;
using PlanT.Terms;

namespace PlanT.ScenarioTests;

/// <summary>
/// Deserializes a scenario JSON file into a <see cref="Scenario"/>: term strings via
/// <see cref="TermParser"/>, everything else via <see cref="System.Text.Json"/>. Every malformed
/// or invalid input surfaces as a <see cref="ScenarioLoadException"/> naming the file and the
/// problem — there is no "skip", per design decision 4.
/// </summary>
internal static class ScenarioLoader
{
    // Unknown properties (a typo like "step" for "steps") are rejected rather than silently
    // ignored — a silently-dropped field would be a coverage hole nobody notices. Case-sensitive
    // camelCase matches every property name in the design's JSON example exactly. A duplicate
    // property is rejected too, rather than letting the last value win, which matches serde's
    // derived deserialization in the Rust runner. Shared with the fixture tests in PlanT.Tests,
    // whose JSON follows the same rules.
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    /// <summary>
    /// Reads and parses the scenario at <paramref name="path"/>. The scenario's declared
    /// <c>name</c> must equal the file's name without extension (design decision 3).
    /// </summary>
    /// <exception cref="ScenarioLoadException">The file could not be read, parsed, or validated.</exception>
    public static Scenario Load(string path)
    {
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (IOException ex)
        {
            throw new ScenarioLoadException(path, "the file could not be read", ex);
        }

        return Parse(path, System.IO.Path.GetFileNameWithoutExtension(path), json);
    }

    /// <summary>
    /// Parses <paramref name="json"/> as a scenario, requiring its declared <c>name</c> to equal
    /// <paramref name="expectedName"/>. Exposed separately from <see cref="Load"/> so the
    /// deserialization and validation rules are unit-testable without touching disk;
    /// <paramref name="path"/> is carried only for error messages.
    /// </summary>
    /// <exception cref="ScenarioLoadException">The JSON is malformed or fails validation.</exception>
    public static Scenario Parse(string path, string expectedName, string json)
    {
        ScenarioDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ScenarioDto>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new ScenarioLoadException(path, $"malformed JSON: {ex.Message}", ex);
        }

        if (dto is null)
        {
            throw new ScenarioLoadException(path, "the file deserialized to null");
        }

        return Build(path, expectedName, dto);
    }

    private static Scenario Build(string path, string expectedName, ScenarioDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            throw new ScenarioLoadException(path, "'name' is required");
        }

        if (dto.Name != expectedName)
        {
            throw new ScenarioLoadException(
                path, $"declared name '{dto.Name}' does not match the file name '{expectedName}'");
        }

        var facts = ParseFacts(path, dto.Facts);
        var schemas = ParseSchemas(path, dto.Schemas);
        var goal = ParseGoal(path, dto.Goal);
        RequireCostVariablesInGoal(path, dto.Schemas, goal);
        var options = ApplyOptions(path, new PlannerOptions(), dto.Options);
        var expectation = BuildExpectation(path, dto.Expect);

        return new Scenario(dto.Name, dto.Description, State.From(facts), schemas, goal, options, expectation);
    }

    private static ImmutableArray<GroundFact> ParseFacts(string path, string?[]? raw) =>
        (raw ?? []).Select(text => ParseGroundFactOrThrow(path, "fact", text)).ToImmutableArray();

    private static Goal ParseGoal(string path, string?[]? raw) =>
        Goal.Of((raw ?? []).Select(text => ParseFactOrThrow(path, "goal condition", text)).ToArray());

    private static ImmutableArray<OperatorSchema> ParseSchemas(string path, SchemaDto?[]? raw) =>
        (raw ?? []).Select(dto => ParseSchema(path, dto)).ToImmutableArray();

    private static OperatorSchema ParseSchema(string path, SchemaDto? dto)
    {
        if (dto is null)
        {
            throw new ScenarioLoadException(path, "a schema entry is null");
        }

        if (string.IsNullOrWhiteSpace(dto.Name))
        {
            throw new ScenarioLoadException(path, "a schema is missing its 'name'");
        }

        var parameters = (dto.Parameters ?? []).Select(token => ParseParameter(path, dto.Name, token)).ToArray();
        var preconditions = ParseFactList(path, dto.Name, "precondition", dto.Preconditions);
        var addList = ParseFactList(path, dto.Name, "add", dto.Add);
        var deleteList = ParseFactList(path, dto.Name, "delete", dto.Delete);
        var cost = ParseSchemaCost(path, dto.Name, dto.Cost);

        return new OperatorSchema(dto.Name, parameters, preconditions, addList, deleteList, cost);
    }

    private static Variable ParseParameter(string path, string schemaName, string? token)
    {
        if (token is null)
        {
            throw new ScenarioLoadException(
                path, $"schema '{schemaName}': a parameter entry is null; expected a '?variable'");
        }

        Fact wrapped;
        try
        {
            // Parameters are bare "?name" tokens, not full term strings; wrapping in a synthetic
            // one-argument fact reuses TermParser's grammar (and its positioned errors) instead of
            // re-implementing variable lexing here. "p" (not "_") because a functor must start
            // with a letter.
            wrapped = TermParser.ParseFact($"p({token})");
        }
        catch (TermParseException ex)
        {
            throw new ScenarioLoadException(
                path, $"schema '{schemaName}': parameter '{token}' is not a valid variable ({ex.Message})", ex);
        }

        if (wrapped.Arguments is [Variable variable])
        {
            return variable;
        }

        throw new ScenarioLoadException(
            path, $"schema '{schemaName}': parameter '{token}' must be a '?variable', not a constant");
    }

    /// <summary>
    /// Parses a bare <c>?variable</c> token outside a schema's <c>parameters</c> list (today, only
    /// <c>cost.variable</c>). Mirrors <see cref="ParseParameter"/>'s wrap-in-a-synthetic-fact trick
    /// to reuse <see cref="TermParser"/>'s grammar and positioned errors.
    /// </summary>
    private static Variable ParseVariableToken(string path, string context, string token)
    {
        Fact wrapped;
        try
        {
            wrapped = TermParser.ParseFact($"p({token})");
        }
        catch (TermParseException ex)
        {
            throw new ScenarioLoadException(path, $"{context}: '{token}' is not a valid variable ({ex.Message})", ex);
        }

        if (wrapped.Arguments is [Variable variable])
        {
            return variable;
        }

        throw new ScenarioLoadException(path, $"{context}: '{token}' must be a '?variable', not a constant");
    }

    /// <summary>
    /// Requires every <c>goalVariableBound</c> cost's <c>variable</c> to occur as an argument of at
    /// least one goal condition. A computed cost can only ever watch a goal variable (schema
    /// parameters are renamed by standardize-apart), so a variable absent from the goal — a typo
    /// like <c>?gg</c> — would stay unbound in both evaluation phases and silently always yield
    /// <c>unbound</c>. Runs after both schemas and goal have parsed, so it never pre-empts either's
    /// own errors; by then every cost object is known to be a well-formed <c>goalVariableBound</c>.
    /// </summary>
    private static void RequireCostVariablesInGoal(string path, SchemaDto?[]? schemas, Goal goal)
    {
        var goalVariables = goal.Conditions
            .SelectMany(condition => condition.Arguments)
            .OfType<Variable>()
            .ToHashSet();

        foreach (var schema in schemas ?? [])
        {
            if (schema!.Cost?.Function is not { Variable: { } token })
            {
                continue;
            }

            var context = $"schema '{schema.Name}' cost";
            if (!goalVariables.Contains(ParseVariableToken(path, context, token)))
            {
                throw new ScenarioLoadException(
                    path,
                    $"{context}: variable '{token}' occurs in no goal condition; " +
                    "'goalVariableBound' must name a goal variable");
            }
        }
    }

    private static ImmutableArray<Fact> ParseFactList(string path, string schemaName, string listKind, string?[]? raw) =>
        (raw ?? []).Select(text => ParseFactOrThrow(path, $"schema '{schemaName}' {listKind}", text)).ToImmutableArray();

    /// <summary>
    /// Parses a schema's <c>cost</c> field (corpus/FORMAT.md, "Schema shape"): a plain number
    /// becomes a <see cref="StaticCost"/>; a <c>{ "fn": ... }</c> object is resolved against the
    /// fixed registry (today, only <c>goalVariableBound</c>) into a <see cref="ComputedCost"/>.
    /// </summary>
    private static ActionCost? ParseSchemaCost(string path, string schemaName, CostDto? dto)
    {
        if (dto is null)
        {
            return null;
        }

        if (dto.Number is double number)
        {
            var cost = ParseOptionalCost(path, $"schema '{schemaName}'", number);
            return new StaticCost(cost!.Value);
        }

        return BuildCostFunction(path, schemaName, dto.Function!);
    }

    /// <summary>
    /// Resolves a <c>cost</c> object against the fixed named-cost-function registry
    /// (corpus/FORMAT.md, "The cost function registry"). The registry currently contains exactly
    /// one function, <c>goalVariableBound</c>: it resolves <c>variable</c> through the
    /// substitution the planner supplies and returns <c>bound</c> when that resolves to a
    /// constant, <c>unbound</c> otherwise — the two-phase evaluation contract documented on
    /// <see cref="ActionCost"/>.
    /// </summary>
    private static ComputedCost BuildCostFunction(string path, string schemaName, CostFunctionDto dto)
    {
        var context = $"schema '{schemaName}' cost";

        if (string.IsNullOrWhiteSpace(dto.Fn))
        {
            throw new ScenarioLoadException(path, $"{context}: 'fn' is required");
        }

        if (dto.Fn != "goalVariableBound")
        {
            throw new ScenarioLoadException(
                path,
                $"{context}: unknown cost function '{dto.Fn}'; the registry contains only 'goalVariableBound'");
        }

        if (string.IsNullOrWhiteSpace(dto.Variable))
        {
            throw new ScenarioLoadException(path, $"{context}: 'variable' is required for 'goalVariableBound'");
        }

        var variable = ParseVariableToken(path, context, dto.Variable);

        if (dto.Unbound is not double unboundValue)
        {
            throw new ScenarioLoadException(path, $"{context}: 'unbound' is required for 'goalVariableBound'");
        }

        Cost unbound;
        try
        {
            unbound = new Cost(unboundValue);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ScenarioLoadException(
                path, $"{context}: unbound cost {unboundValue} is invalid ({ex.Message})", ex);
        }

        if (dto.Bound is not double boundValue)
        {
            throw new ScenarioLoadException(path, $"{context}: 'bound' is required for 'goalVariableBound'");
        }

        Cost bound;
        try
        {
            bound = new Cost(boundValue);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ScenarioLoadException(
                path, $"{context}: bound cost {boundValue} is invalid ({ex.Message})", ex);
        }

        return new ComputedCost((bindings, _) => bindings.Walk(variable) switch
        {
            Constant => bound,
            _ => unbound,
        });
    }

    private static GroundFact ParseGroundFactOrThrow(string path, string context, string? text)
    {
        if (text is null)
        {
            throw new ScenarioLoadException(path, $"a {context} entry is null; expected a term string");
        }

        try
        {
            return TermParser.ParseGroundFact(text);
        }
        catch (TermParseException ex)
        {
            throw new ScenarioLoadException(path, $"{context} '{text}': {ex.Message}", ex);
        }
    }

    private static Fact ParseFactOrThrow(string path, string context, string? text)
    {
        if (text is null)
        {
            throw new ScenarioLoadException(path, $"a {context} entry is null; expected a term string");
        }

        try
        {
            return TermParser.ParseFact(text);
        }
        catch (TermParseException ex)
        {
            throw new ScenarioLoadException(path, $"{context} '{text}': {ex.Message}", ex);
        }
    }

    private static Cost? ParseOptionalCost(string path, string context, double? value)
    {
        if (value is not double cost)
        {
            return null;
        }

        try
        {
            return new Cost(cost);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new ScenarioLoadException(path, $"{context}: cost {cost} is invalid ({ex.Message})", ex);
        }
    }

    /// <summary>
    /// Applies the fields <paramref name="dto"/> sets over <paramref name="options"/>. Shared with
    /// the search-trace runner in PlanT.Tests, whose fixtures override a scenario's own options.
    /// <paramref name="path"/> is carried only for error messages.
    /// </summary>
    /// <exception cref="ScenarioLoadException"><c>maxNodesCreated</c> or <c>maxSelectionRevisits</c> is negative.</exception>
    internal static PlannerOptions ApplyOptions(string path, PlannerOptions options, OptionsDto? dto)
    {
        if (dto is null)
        {
            return options;
        }

        if (dto.MaxIterations is int maxIterations)
        {
            options = options with { MaxIterations = maxIterations };
        }

        // corpus/FORMAT.md, "Malformed files always fail": a negative limit is rejected, and a
        // fraction never reaches here because it does not deserialize into an int. Zero is a limit
        // (the search fails before the root), not "unbounded".
        if (dto.MaxNodesCreated is int maxNodesCreated)
        {
            if (maxNodesCreated < 0)
            {
                throw new ScenarioLoadException(
                    path, $"options.maxNodesCreated: {maxNodesCreated} must be non-negative");
            }

            options = options with { MaxNodesCreated = maxNodesCreated };
        }

        if (dto.TimeoutMs is int timeoutMs)
        {
            options = options with { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
        }

        if (dto.MaxPlanLength is int maxPlanLength)
        {
            options = options with { MaxPlanLength = maxPlanLength };
        }

        if (dto.MaxSelectionRevisits is int maxSelectionRevisits)
        {
            if (maxSelectionRevisits < 0)
            {
                throw new ScenarioLoadException(
                    path, $"options.maxSelectionRevisits: {maxSelectionRevisits} must be non-negative");
            }

            options = options with { MaxSelectionRevisits = maxSelectionRevisits };
        }

        if (dto.BranchOverTiedConditions is bool branchOverTiedConditions)
        {
            options = options with { BranchOverTiedConditions = branchOverTiedConditions };
        }

        return options;
    }

    private static Expectation BuildExpectation(string path, ExpectDto? dto)
    {
        if (dto is null || string.IsNullOrWhiteSpace(dto.Kind))
        {
            throw new ScenarioLoadException(path, "'expect' is required and must declare a 'kind'");
        }

        return dto.Kind switch
        {
            "plan" => BuildExpectPlan(path, dto),
            "alreadySatisfied" => BuildExpectAlreadySatisfied(path, dto),
            "failure" => BuildExpectFailure(path, dto),
            "schemaRejection" => BuildExpectSchemaRejection(path, dto),
            _ => throw new ScenarioLoadException(path, $"unknown expectation kind '{dto.Kind}'"),
        };
    }

    /// <summary>
    /// <c>nodesExpanded</c> is malformed on <c>alreadySatisfied</c> (which already asserts zero
    /// nodes by definition — the only value the field could legally carry there adds nothing) and
    /// on <c>schemaRejection</c> (which never calls the planner at all) — corpus/FORMAT.md,
    /// "Optional node-count pin".
    /// </summary>
    private static ExpectAlreadySatisfied BuildExpectAlreadySatisfied(string path, ExpectDto dto)
    {
        RejectNodesExpanded(path, "alreadySatisfied", dto.NodesExpanded);
        return new ExpectAlreadySatisfied();
    }

    private static void RejectNodesExpanded(string path, string kind, int? nodesExpanded)
    {
        if (nodesExpanded is not null)
        {
            throw new ScenarioLoadException(
                path, $"'nodesExpanded' is not meaningful alongside expect.kind '{kind}'");
        }
    }

    private static int? ParseNonNegativeNodesExpanded(string path, int? nodesExpanded)
    {
        if (nodesExpanded is int value && value < 0)
        {
            throw new ScenarioLoadException(path, $"expect.nodesExpanded: {value} must be non-negative");
        }

        return nodesExpanded;
    }

    private static ExpectPlan BuildExpectPlan(string path, ExpectDto dto)
    {
        ImmutableArray<GroundFact>? steps = dto.Steps is null
            ? null
            : dto.Steps.Select(text => ParseGroundFactOrThrow(path, "expect.steps", text)).ToImmutableArray();

        var totalCost = ParseOptionalCost(path, "expect.totalCost", dto.TotalCost);
        var maxTotalCost = ParseOptionalCost(path, "expect.maxTotalCost", dto.MaxTotalCost);

        if (steps is null && dto.Length is null && totalCost is null && maxTotalCost is null)
        {
            throw new ScenarioLoadException(
                path, "expect.kind 'plan' requires at least one of 'steps', 'length', 'totalCost', or 'maxTotalCost'");
        }

        var nodesExpanded = ParseNonNegativeNodesExpanded(path, dto.NodesExpanded);

        return new ExpectPlan(steps, dto.Length, totalCost, maxTotalCost, nodesExpanded);
    }

    private static ExpectPlanningFailure BuildExpectFailure(string path, ExpectDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.FailureKind))
        {
            throw new ScenarioLoadException(path, "expect.kind 'failure' requires 'failureKind'");
        }

        var failureKind = dto.FailureKind switch
        {
            "searchExhausted" => PlanningFailureKind.SearchExhausted,
            "iterationLimitReached" => PlanningFailureKind.IterationLimitReached,
            "nodeLimitReached" => PlanningFailureKind.NodeLimitReached,
            "timeoutReached" => PlanningFailureKind.TimeoutReached,
            "ungroundPlanStep" => PlanningFailureKind.UngroundPlanStep,
            _ => throw new ScenarioLoadException(path, $"unknown failureKind '{dto.FailureKind}'"),
        };

        // 'ungroundedSchema'/'ungroundedSymbol' are only meaningful alongside 'ungroundPlanStep'
        // (corpus/FORMAT.md, "Malformed files always fail") — every other failure kind never
        // populates PlanningFailure.Ungrounded, so asserting against it would be a scenario
        // authoring mistake, not a real check.
        if (failureKind != PlanningFailureKind.UngroundPlanStep
            && (dto.UngroundedSchema is not null || dto.UngroundedSymbol is not null))
        {
            throw new ScenarioLoadException(
                path,
                "'ungroundedSchema'/'ungroundedSymbol' are only meaningful alongside failureKind 'ungroundPlanStep'");
        }

        var nodesExpanded = ParseNonNegativeNodesExpanded(path, dto.NodesExpanded);

        return new ExpectPlanningFailure(failureKind, dto.UngroundedSchema, dto.UngroundedSymbol, nodesExpanded);
    }

    private static ExpectSchemaRejection BuildExpectSchemaRejection(string path, ExpectDto dto)
    {
        RejectNodesExpanded(path, "schemaRejection", dto.NodesExpanded);

        if (dto.ErrorKinds is null || dto.ErrorKinds.Length == 0)
        {
            throw new ScenarioLoadException(path, "expect.kind 'schemaRejection' requires a non-empty 'errorKinds'");
        }

        var kinds = dto.ErrorKinds.Select(raw => ParseErrorKind(path, raw)).ToImmutableArray();
        return new ExpectSchemaRejection(kinds);
    }

    private static SchemaValidationErrorKind ParseErrorKind(string path, string? raw) => raw switch
    {
        "unboundEffectVariable" => SchemaValidationErrorKind.UnboundEffectVariable,
        "duplicateSchemaSignature" => SchemaValidationErrorKind.DuplicateSchemaSignature,
        "unusedParameter" => SchemaValidationErrorKind.UnusedParameter,
        "unbindableParameter" => SchemaValidationErrorKind.UnbindableParameter,
        _ => throw new ScenarioLoadException(path, $"unknown errorKind '{raw}'"),
    };

    private sealed class ScenarioDto
    {
        public string? Name { get; set; }

        public string? Description { get; set; }

        public string?[]? Facts { get; set; }

        public SchemaDto?[]? Schemas { get; set; }

        public string?[]? Goal { get; set; }

        public OptionsDto? Options { get; set; }

        public ExpectDto? Expect { get; set; }
    }

    private sealed class SchemaDto
    {
        public string? Name { get; set; }

        public string?[]? Parameters { get; set; }

        public string?[]? Preconditions { get; set; }

        public string?[]? Add { get; set; }

        public string?[]? Delete { get; set; }

        public CostDto? Cost { get; set; }
    }

    /// <summary>
    /// A schema's <c>cost</c> field (corpus/FORMAT.md, "Schema shape"): either a plain number (a
    /// static cost, as before this task), or an object naming a registry function
    /// (<c>{ "fn": "goalVariableBound", ... }</c>). Deserialized through
    /// <see cref="CostDtoJsonConverter"/> since <see cref="JsonSerializer"/> has no built-in
    /// "number or object" union support; every existing numeric-<c>cost</c> scenario keeps
    /// parsing exactly as before.
    /// </summary>
    [JsonConverter(typeof(CostDtoJsonConverter))]
    private sealed class CostDto
    {
        /// <summary>Set when <c>cost</c> was a plain JSON number.</summary>
        public double? Number { get; set; }

        /// <summary>Set when <c>cost</c> was a <c>{ "fn": ... }</c> object.</summary>
        public CostFunctionDto? Function { get; set; }
    }

    /// <summary>
    /// The <c>cost</c> object shape naming a registry function. Every field is nullable so
    /// <see cref="ParseSchemaCost(string, string, CostDto?)"/> can report a precise "missing
    /// field" message rather than an opaque deserialization failure — mirrors
    /// <c>rust/crates/plant-planner/tests/corpus/model.rs</c>'s <c>CostFunctionDto</c>.
    /// </summary>
    private sealed class CostFunctionDto
    {
        public string? Fn { get; set; }

        public string? Variable { get; set; }

        public double? Unbound { get; set; }

        public double? Bound { get; set; }
    }

    /// <summary>
    /// Reads a schema's <c>cost</c> field as either a JSON number (into
    /// <see cref="CostDto.Number"/>) or an object (into <see cref="CostDto.Function"/>), rejecting
    /// any other shape or any unexpected property inside the object exactly as loudly as every
    /// other unknown-property rule in this loader (corpus/FORMAT.md, "Malformed files always
    /// fail").
    /// </summary>
    private sealed class CostDtoJsonConverter : JsonConverter<CostDto>
    {
        public override CostDto Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number)
            {
                return new CostDto { Number = ReadFiniteNumber(ref reader, "'cost'") };
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("'cost' must be a number or an object naming a cost function");
            }

            string? fn = null;
            string? variable = null;
            double? unbound = null;
            double? bound = null;
            var seen = new HashSet<string>(StringComparer.Ordinal);

            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    throw new JsonException("malformed 'cost' object");
                }

                var propertyName = reader.GetString();
                if (propertyName is not null && !seen.Add(propertyName))
                {
                    throw new JsonException($"'cost' object: duplicate property '{propertyName}'");
                }

                if (!reader.Read())
                {
                    throw new JsonException($"'cost' object: property '{propertyName}' has no value");
                }

                switch (propertyName)
                {
                    case "fn":
                        fn = ReadOptionalString(ref reader, "'cost' object: 'fn'");
                        break;
                    case "variable":
                        variable = ReadOptionalString(ref reader, "'cost' object: 'variable'");
                        break;
                    case "unbound":
                        unbound = ReadFiniteNumber(ref reader, "'cost' object: 'unbound'");
                        break;
                    case "bound":
                        bound = ReadFiniteNumber(ref reader, "'cost' object: 'bound'");
                        break;
                    default:
                        throw new JsonException($"'cost' object: unknown property '{propertyName}'");
                }
            }

            return new CostDto
            {
                Function = new CostFunctionDto { Fn = fn, Variable = variable, Unbound = unbound, Bound = bound },
            };
        }

        // Explicit token-type and range checks rather than bare GetString/GetDouble: those throw
        // InvalidOperationException on a wrong token type, and GetDouble silently yields ±∞ for an
        // out-of-range literal like 1e400. Both used to reach a ScenarioLoadException only
        // indirectly (the serializer's rethrow, or Cost's validation) with a message that never
        // named the property; this names it.
        private static double ReadFiniteNumber(ref Utf8JsonReader reader, string context)
        {
            if (reader.TokenType != JsonTokenType.Number)
            {
                throw new JsonException($"{context} must be a number, not {reader.TokenType}");
            }

            if (!reader.TryGetDouble(out var value) || !double.IsFinite(value))
            {
                throw new JsonException($"{context} is out of range for a finite number");
            }

            return value;
        }

        // A JSON null stays null so the "'fn' is required"-style checks downstream report it.
        private static string? ReadOptionalString(ref Utf8JsonReader reader, string context) =>
            reader.TokenType switch
            {
                JsonTokenType.String => reader.GetString(),
                JsonTokenType.Null => null,
                _ => throw new JsonException($"{context} must be a string, not {reader.TokenType}"),
            };

        public override void Write(Utf8JsonWriter writer, CostDto value, JsonSerializerOptions options) =>
            throw new NotSupportedException("Scenario DTOs are read-only; writing is never needed.");
    }

    /// <summary>The <c>options</c> object (corpus/FORMAT.md); an absent field keeps its default.</summary>
    internal sealed class OptionsDto
    {
        public int? MaxIterations { get; set; }

        /// <summary>
        /// The created-node limit: a whole number of zero or more. A fraction fails to deserialize
        /// into this <c>int?</c>; a negative value is rejected by <see cref="ApplyOptions"/>.
        /// </summary>
        public int? MaxNodesCreated { get; set; }

        public int? TimeoutMs { get; set; }

        public int? MaxPlanLength { get; set; }

        /// <summary>A whole number of zero or more, checked as <see cref="MaxNodesCreated"/> is.</summary>
        public int? MaxSelectionRevisits { get; set; }

        public bool? BranchOverTiedConditions { get; set; }
    }

    private sealed class ExpectDto
    {
        public string? Kind { get; set; }

        public string?[]? Steps { get; set; }

        public int? Length { get; set; }

        public double? TotalCost { get; set; }

        public double? MaxTotalCost { get; set; }

        public string? FailureKind { get; set; }

        public string? UngroundedSchema { get; set; }

        public string? UngroundedSymbol { get; set; }

        public string?[]? ErrorKinds { get; set; }

        /// <summary>
        /// The optional node-count pin (corpus/FORMAT.md, "Optional node-count pin"). Legal only
        /// on <c>plan</c> and <c>failure</c> expectations; <see cref="BuildExpectation"/> rejects
        /// it on <c>alreadySatisfied</c> and <c>schemaRejection</c>, and rejects a negative value.
        /// A non-integer JSON value (e.g. <c>4.5</c>) fails to deserialize into this <c>int?</c>
        /// field, surfacing as a "malformed JSON" <see cref="ScenarioLoadException"/> exactly like
        /// the existing <see cref="Length"/> field.
        /// </summary>
        public int? NodesExpanded { get; set; }
    }
}