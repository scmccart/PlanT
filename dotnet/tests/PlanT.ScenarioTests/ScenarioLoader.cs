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
    // camelCase matches every property name in the design's JSON example exactly.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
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
        var options = BuildOptions(dto.Options);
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

    private static ImmutableArray<Fact> ParseFactList(string path, string schemaName, string listKind, string?[]? raw) =>
        (raw ?? []).Select(text => ParseFactOrThrow(path, $"schema '{schemaName}' {listKind}", text)).ToImmutableArray();

    private static StaticCost? ParseSchemaCost(string path, string schemaName, double? value)
    {
        var cost = ParseOptionalCost(path, $"schema '{schemaName}'", value);
        return cost is null ? null : new StaticCost(cost.Value);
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

    private static PlannerOptions BuildOptions(OptionsDto? dto)
    {
        var options = new PlannerOptions();

        if (dto is null)
        {
            return options;
        }

        if (dto.MaxIterations is int maxIterations)
        {
            options = options with { MaxIterations = maxIterations };
        }

        if (dto.TimeoutMs is int timeoutMs)
        {
            options = options with { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
        }

        if (dto.MaxPlanLength is int maxPlanLength)
        {
            options = options with { MaxPlanLength = maxPlanLength };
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
            "alreadySatisfied" => new ExpectAlreadySatisfied(),
            "failure" => BuildExpectFailure(path, dto),
            "schemaRejection" => BuildExpectSchemaRejection(path, dto),
            _ => throw new ScenarioLoadException(path, $"unknown expectation kind '{dto.Kind}'"),
        };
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

        return new ExpectPlan(steps, dto.Length, totalCost, maxTotalCost);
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

        return new ExpectPlanningFailure(failureKind, dto.UngroundedSchema, dto.UngroundedSymbol);
    }

    private static ExpectSchemaRejection BuildExpectSchemaRejection(string path, ExpectDto dto)
    {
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

        public double? Cost { get; set; }
    }

    private sealed class OptionsDto
    {
        public int? MaxIterations { get; set; }

        public int? TimeoutMs { get; set; }

        public int? MaxPlanLength { get; set; }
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
    }
}