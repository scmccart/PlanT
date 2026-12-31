using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

using Planter.Goals;
using Planter.Numbers;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;

namespace Planter.ScenarioTests;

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
    // derived deserialization in the Rust runner. Shared with the fixture tests in Planter.Tests,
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
        var limits = (dto.Limits ?? []).Select(limit => ParseLimit(path, limit)).ToImmutableArray();
        var goal = ParseGoal(path, dto.Goal);
        var strategy = dto.Options?.Strategy;
        if (dto.Options is not null)
        {
            dto.Options.Strategy = null;
        }

        var options = ApplyOptions(path, OptionsNaming(path, strategy), dto.Options);
        var expectation = BuildExpectation(path, dto.Expect);
        if (expectation is ExpectPlanningFailure { BrokenLimit: int position } && position >= limits.Length)
        {
            throw new ScenarioLoadException(
                path,
                $"expect.brokenLimit: {position} is not the position of a limit; the scenario states {limits.Length}");
        }

        if (strategy is null && expectation is not ExpectSchemaRejection)
        {
            throw new ScenarioLoadException(
                path, "'options.strategy' is required: 'forward', 'forwardFast' or 'backward'");
        }

        return new Scenario(
            dto.Name, dto.Description, State.From(facts), facts, schemas, limits, goal, options, expectation);
    }

    // Default options that name the strategy. A scenario that names none calls no planner, or fails
    // to load once its expectation has been read, so what stands in for it is never planned with.
    private static PlannerOptions OptionsNaming(string path, string? strategy) => new()
    {
        Strategy = strategy switch
        {
            "forward" => PlanningStrategy.Forward,
            "forwardFast" => PlanningStrategy.ForwardFast,
            "backward" or null => PlanningStrategy.Backward,
            _ => throw new ScenarioLoadException(
                path,
                $"options.strategy: unknown strategy '{strategy}'; expected 'forward', 'forwardFast' or 'backward'"),
        },
    };

    private static ImmutableArray<GroundFact> ParseFacts(string path, string?[]? raw) =>
        (raw ?? []).Select(text => ParseGroundFactOrThrow(path, "fact", text)).ToImmutableArray();

    private static Goal ParseGoal(string path, string?[]? raw)
    {
        var (conditions, comparisons) = ParseConditions(path, "goal condition", raw);
        try
        {
            return Goal.WithComparisons(conditions, comparisons);
        }
        catch (ArgumentException ex)
        {
            throw new ScenarioLoadException(path, $"goal: {ex.Message}", ex);
        }
    }

    // The terms of raw, and its comparisons, each in the order written.
    private static (List<Fact> Facts, List<Comparison> Comparisons) ParseConditions(
        string path, string context, string?[]? raw)
    {
        var facts = new List<Fact>();
        var comparisons = new List<Comparison>();
        foreach (var text in raw ?? [])
        {
            var (fact, comparison) = ParseOrThrow(path, context, text, TermParser.ParseCondition);
            if (fact is null)
            {
                comparisons.Add(comparison!);
            }
            else
            {
                facts.Add(fact);
            }
        }

        return (facts, comparisons);
    }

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

        var parameters = (dto.Parameters ?? [])
            .Select(token => ParseParameter(path, $"schema '{dto.Name}'", token))
            .ToArray();
        var (preconditions, comparisons) =
            ParseConditions(path, $"schema '{dto.Name}' precondition", dto.Preconditions);
        var addList = (dto.Add ?? [])
            .Select(text => ParseOrThrow(path, $"schema '{dto.Name}' add", text, TermParser.ParseEffect))
            .ToArray();
        var deleteList = ParseFactList(path, dto.Name, "delete", dto.Delete);
        var cost = ParseSchemaCost(path, dto.Name, dto.Cost, parameters);

        return new OperatorSchema(dto.Name, parameters, preconditions, [], deleteList, cost)
            .WithComparisons(comparisons)
            .WithAddList(addList);
    }

    // A limit is built without being judged: what registration rejects must load as data
    // (corpus/FORMAT.md, "Limit shape").
    private static Limit ParseLimit(string path, LimitDto? dto)
    {
        if (dto is null)
        {
            throw new ScenarioLoadException(path, "a limit entry is null");
        }

        if (dto.Count is not long count)
        {
            throw new ScenarioLoadException(path, "a limit is missing its 'count'");
        }

        if (count is < 0 or > Limit.MaxCount)
        {
            throw new ScenarioLoadException(path, $"a limit's count must be 0 to {Limit.MaxCount}, not {count}");
        }

        var key = (dto.Key ?? []).Select(token => ParseParameter(path, "a limit", token)).ToArray();
        var patterns = (dto.Patterns ?? []).Select(text => ParseFactOrThrow(path, "limit pattern", text)).ToArray();
        return new Limit((int)count, key, patterns);
    }

    // `owner` names what the token belongs to in an error, such as "schema 'Move'".
    private static Variable ParseParameter(string path, string owner, string? token)
    {
        if (token is null)
        {
            throw new ScenarioLoadException(path, $"{owner}: a parameter entry is null; expected a '?variable'");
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
                path, $"{owner}: parameter '{token}' is not a valid variable ({ex.Message})", ex);
        }

        if (wrapped.Arguments is [Variable variable])
        {
            return variable;
        }

        throw new ScenarioLoadException(
            path, $"{owner}: parameter '{token}' must be a '?variable', not a constant");
    }

    private static ImmutableArray<Fact> ParseFactList(string path, string schemaName, string listKind, string?[]? raw) =>
        (raw ?? []).Select(text => ParseFactOrThrow(path, $"schema '{schemaName}' {listKind}", text)).ToImmutableArray();

    /// <summary>
    /// Parses a schema's <c>cost</c> field (corpus/FORMAT.md, "Schema shape"): a plain number
    /// becomes a <see cref="StaticCost"/>; a <c>{ "fn": ... }</c> object is resolved against the
    /// fixed registry into a <see cref="ComputedCost"/>.
    /// </summary>
    private static ActionCost? ParseSchemaCost(string path, string schemaName, CostDto? dto, Variable[] parameters)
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

        return CostFunctions.Build(path, schemaName, dto.Function!, parameters);
    }

    private static GroundFact ParseGroundFactOrThrow(string path, string context, string? text) =>
        ParseOrThrow(path, context, text, TermParser.ParseGroundFact);

    private static Fact ParseFactOrThrow(string path, string context, string? text) =>
        ParseOrThrow(path, context, text, TermParser.ParseFact);

    private static T ParseOrThrow<T>(string path, string context, string? text, Func<string, T> parse)
    {
        if (text is null)
        {
            throw new ScenarioLoadException(path, $"a {context} entry is null; expected a term string");
        }

        try
        {
            return parse(text);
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
    /// the search-trace runner in Planter.Tests, whose fixtures override a scenario's own options.
    /// <paramref name="path"/> is carried only for error messages.
    /// </summary>
    /// <exception cref="ScenarioLoadException">
    /// A limit is negative, the strategy of <paramref name="options"/> does not read an option the
    /// object sets, or the object names a strategy.
    /// </exception>
    internal static PlannerOptions ApplyOptions(string path, PlannerOptions options, OptionsDto? dto)
    {
        if (dto is null)
        {
            return options;
        }

        if (dto.Strategy is not null)
        {
            throw new ScenarioLoadException(path, "options.strategy: only a scenario names its strategy");
        }

        var backward = options.Strategy is BackwardStrategy;
        (string Option, bool Unread)[] checks =
        [
            ("maxGroundSteps", dto.MaxGroundSteps is not null && backward),
            ("maxSelectionRevisits", dto.MaxSelectionRevisits is not null && !backward),
            ("branchOverTiedConditions", dto.BranchOverTiedConditions is not null && !backward),
        ];
        foreach (var (option, unread) in checks)
        {
            if (unread)
            {
                throw new ScenarioLoadException(
                    path, $"options.{option}: the strategy '{options.Strategy.Name}' does not read this option");
            }
        }

        if (dto.MaxGroundSteps is int maxGroundSteps)
        {
            if (maxGroundSteps < 0)
            {
                throw new ScenarioLoadException(
                    path, $"options.maxGroundSteps: {maxGroundSteps} must be non-negative");
            }

            options = options with { MaxGroundSteps = maxGroundSteps };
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

            options = options with
            {
                Strategy = (BackwardStrategy)options.Strategy with { MaxSelectionRevisits = maxSelectionRevisits },
            };
        }

        if (dto.BranchOverTiedConditions is bool branchOverTiedConditions)
        {
            options = options with
            {
                Strategy = (BackwardStrategy)options.Strategy with { BranchOverTiedConditions = branchOverTiedConditions },
            };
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
            "strategyCannotHandleModel" => PlanningFailureKind.StrategyCannotHandleModel,
            "groundStepLimitReached" => PlanningFailureKind.GroundStepLimitReached,
            "limitBroken" => PlanningFailureKind.LimitBroken,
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

        var refusal = BuildRefusal(path, dto);
        if ((refusal is not null) != (failureKind == PlanningFailureKind.StrategyCannotHandleModel))
        {
            throw new ScenarioLoadException(
                path,
                "'refusedOperator' or 'refusedGoal' is required alongside failureKind "
                + "'strategyCannotHandleModel', and meaningful only there");
        }

        if (dto.BrokenLimit is int brokenLimit && brokenLimit < 0)
        {
            throw new ScenarioLoadException(path, $"expect.brokenLimit: {brokenLimit} must be non-negative");
        }

        if (dto.BrokenAtStep is int brokenAtStep && brokenAtStep < 0)
        {
            throw new ScenarioLoadException(path, $"expect.brokenAtStep: {brokenAtStep} must be non-negative");
        }

        var limitBroken = failureKind == PlanningFailureKind.LimitBroken;
        if (limitBroken && dto.BrokenLimit is null)
        {
            throw new ScenarioLoadException(path, "'brokenLimit' is required alongside failureKind 'limitBroken'");
        }

        if (dto.BrokenLimit is not null && !limitBroken && failureKind != PlanningFailureKind.SearchExhausted)
        {
            throw new ScenarioLoadException(
                path, "'brokenLimit' is only meaningful alongside failureKind 'limitBroken' or 'searchExhausted'");
        }

        if (dto.BrokenAtStep is not null && !limitBroken)
        {
            throw new ScenarioLoadException(path, "'brokenAtStep' is only meaningful alongside failureKind 'limitBroken'");
        }

        var nodesExpanded = ParseNonNegativeNodesExpanded(path, dto.NodesExpanded);

        return new ExpectPlanningFailure(
            failureKind,
            dto.UngroundedSchema,
            dto.UngroundedSymbol,
            nodesExpanded,
            refusal,
            dto.BrokenLimit,
            dto.BrokenAtStep);
    }

    private static ExpectedRefusal? BuildRefusal(string path, ExpectDto dto) =>
        (dto.RefusedOperator, dto.RefusedParameter, dto.RefusedGoal) switch
        {
            ({ } name, { } parameter, null) => new ParameterRefusal(name, parameter),
            ({ } name, null, null) => new NumbersRefusal(name),
            (null, null, true) => new NumbersRefusal(Operator: null),
            (null, null, null) => null,
            _ => throw new ScenarioLoadException(
                path, "a refusal is 'refusedOperator', alone or with 'refusedParameter', or 'refusedGoal': true"),
        };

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
        "unboundNumericVariable" => SchemaValidationErrorKind.UnboundNumericVariable,
        "limitCountOutOfRange" => SchemaValidationErrorKind.LimitCountOutOfRange,
        "limitWithoutPattern" => SchemaValidationErrorKind.LimitWithoutPattern,
        "limitKeyNotInPattern" => SchemaValidationErrorKind.LimitKeyNotInPattern,
        "limitVariableShared" => SchemaValidationErrorKind.LimitVariableShared,
        _ => throw new ScenarioLoadException(path, $"unknown errorKind '{raw}'"),
    };

    private sealed class ScenarioDto
    {
        public string? Name { get; set; }

        public string? Description { get; set; }

        public string?[]? Facts { get; set; }

        public SchemaDto?[]? Schemas { get; set; }

        public LimitDto?[]? Limits { get; set; }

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

    /// <summary>A limit entry (corpus/FORMAT.md, "Limit shape").</summary>
    private sealed class LimitDto
    {
        public long? Count { get; set; }

        public string?[]? Key { get; set; }

        public string?[]? Patterns { get; set; }
    }

    /// <summary>
    /// A schema's <c>cost</c> field (corpus/FORMAT.md, "Schema shape"): either a plain number (a
    /// static cost, as before this task), or an object naming a registry function
    /// (<c>{ "fn": "argumentKnown", ... }</c>). Deserialized through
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

            var function = new CostFunctionDto();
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
                        function.Fn = ReadOptionalString(ref reader, "'cost' object: 'fn'");
                        break;
                    case "parameter":
                        function.Parameter = ReadOptionalString(ref reader, "'cost' object: 'parameter'");
                        break;
                    case "unknown":
                        function.Unknown = ReadOptionalNumber(ref reader, "'cost' object: 'unknown'");
                        break;
                    case "known":
                        function.Known = ReadOptionalNumber(ref reader, "'cost' object: 'known'");
                        break;
                    case "prices":
                        function.Prices = ReadPrices(ref reader);
                        break;
                    case "otherwise":
                        function.Otherwise = ReadOptionalNumber(ref reader, "'cost' object: 'otherwise'");
                        break;
                    default:
                        throw new JsonException($"'cost' object: unknown property '{propertyName}'");
                }
            }

            return new CostDto { Function = function };
        }

        private static double? ReadOptionalNumber(ref Utf8JsonReader reader, string context) =>
            reader.TokenType == JsonTokenType.Null ? null : ReadFiniteNumber(ref reader, context);

        // An array of pairs, each a term string and a number.
        private static List<(string Constant, double Price)>? ReadPrices(ref Utf8JsonReader reader)
        {
            const string context = "'cost' object: 'prices' must be an array of [constant, number] pairs";
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException(context);
            }

            var prices = new List<(string Constant, double Price)>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (reader.TokenType != JsonTokenType.StartArray
                    || !reader.Read()
                    || reader.TokenType != JsonTokenType.String)
                {
                    throw new JsonException(context);
                }

                var constant = reader.GetString()!;
                if (!reader.Read())
                {
                    throw new JsonException(context);
                }

                var price = ReadFiniteNumber(ref reader, "'cost' object: 'prices'");
                if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
                {
                    throw new JsonException(context);
                }

                prices.Add((constant, price));
            }

            return prices;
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

        /// <summary>Only a scenario names its strategy; <see cref="ApplyOptions"/> rejects it elsewhere.</summary>
        public string? Strategy { get; set; }

        /// <summary>A whole number of zero or more, for a forward strategy only.</summary>
        public int? MaxGroundSteps { get; set; }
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

        public string? RefusedOperator { get; set; }

        public string? RefusedParameter { get; set; }

        public bool? RefusedGoal { get; set; }

        /// <summary>A position in the scenario's <c>limits</c>, from 0.</summary>
        public int? BrokenLimit { get; set; }

        /// <summary>A position in the plan, from 0.</summary>
        public int? BrokenAtStep { get; set; }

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