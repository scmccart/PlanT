using System.Collections.Immutable;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using Planter.Operators;
using Planter.Planning;
using Planter.ScenarioTests;
using Planter.Terms;

namespace Planter.Tests.Planning;

/// <summary>A search-trace fixture that breaks the format of <c>fixtures/search-trace/README.md</c>.</summary>
internal sealed class SearchTraceFormatException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>One parsed fixture file.</summary>
internal sealed record SearchTraceCase(
    string Name, string Scenario, ScenarioLoader.OptionsDto? Options, ImmutableArray<JsonElement> Events);

/// <summary>
/// Runs the shared search-trace fixtures (<c>fixtures/search-trace/README.md</c>): loads a case,
/// plans its scenario with an observer, encodes the events, and compares the two lists. The Rust
/// twin is <c>rust/crates/planter-planner/tests/trace/mod.rs</c>.
/// </summary>
/// <summary>
/// One of the two runs <c>fixtures/search-trace/README.md</c> step 3 requires of every case.
/// </summary>
/// <param name="Label">The run's name in a mismatch message.</param>
/// <param name="CandidateOrdering">The ordering supplied for the call, or none.</param>
internal sealed record SearchTraceRun(string Label, IComparer<GroundFact>? CandidateOrdering)
{
    /// <summary>The canonical order, ascending, supplied as the call's candidate ordering.</summary>
    public static readonly SearchTraceRun CanonicalAscending = new("canonical order, ascending", CanonicalFactComparer.Ascending);

    /// <summary>
    /// No candidate ordering for the call, from a state that has no default ordering. The planner
    /// then tries matching facts in the canonical condition order, ascending, so this run must give
    /// the same events as the other.
    /// </summary>
    public static readonly SearchTraceRun NoOrdering = new("no candidate ordering", CandidateOrdering: null);

    /// <summary>Both runs, in the order the README lists them.</summary>
    public static readonly ImmutableArray<SearchTraceRun> All = [CanonicalAscending, NoOrdering];
}

internal static class SearchTraceRunner
{
    /// <summary>The fixtures, linked into the test output by <c>Planter.Tests.csproj</c>.</summary>
    public static readonly string Root = Path.Combine(AppContext.BaseDirectory, "SharedFixtures", "search-trace");

    /// <summary>The scenario corpus, linked the same way.</summary>
    public static readonly string CorpusRoot = Path.Combine(AppContext.BaseDirectory, "Corpus");

    // Relaxed so a mismatch message shows `?t'1` rather than its escape sequence.
    private static readonly JsonSerializerOptions Display = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The case files in <paramref name="directory"/>, in name order; never empty.</summary>
    /// <exception cref="SearchTraceFormatException">There are none.</exception>
    public static string[] Discover(string directory)
    {
        var names = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.json").Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal).ToArray()
            : [];
        return names.Length > 0 ? names : throw new SearchTraceFormatException($"{directory}: no search-trace cases");
    }

    /// <summary>
    /// Parses one fixture. An unknown field here or in <c>options</c> is rejected; one in an event
    /// is caught by the exact comparison.
    /// </summary>
    /// <exception cref="SearchTraceFormatException">The JSON does not have the documented shape.</exception>
    public static SearchTraceCase Parse(string name, string json)
    {
        CaseDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<CaseDto>(json, ScenarioLoader.JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new SearchTraceFormatException($"{name}: {ex.Message}", ex);
        }

        SearchTraceFormatException Missing(string field) => new($"{name}: '{field}' is required");

        _ = dto?.Description ?? throw Missing("description");
        return new SearchTraceCase(
            name,
            dto.Scenario ?? throw Missing("scenario"),
            dto.Options,
            [.. dto.Events ?? throw Missing("events")]);
    }

    /// <summary>Loads the one corpus scenario called <paramref name="name"/>, whatever its area.</summary>
    /// <exception cref="SearchTraceFormatException">There is not exactly one.</exception>
    public static Scenario LoadScenario(string name)
    {
        var paths = Directory.EnumerateFiles(CorpusRoot, "*.json", SearchOption.AllDirectories)
            .Where(path => Path.GetFileNameWithoutExtension(path) == name)
            .ToArray();
        return paths is [var path]
            ? ScenarioLoader.Load(path)
            : throw new SearchTraceFormatException($"{paths.Length} corpus scenarios named '{name}'");
    }

    /// <summary>
    /// Plans the case's scenario under <paramref name="run"/>'s candidate ordering, with the case's
    /// options over the scenario's own, and returns what the observer received.
    /// </summary>
    /// <exception cref="SearchTraceFormatException">
    /// The scenario's state has a default ordering, which would stand in for the ordering the
    /// no-ordering run leaves out.
    /// </exception>
    public static List<SearchEvent> Observe(SearchTraceCase traceCase, SearchTraceRun run) =>
        ObserveWithCount(traceCase, run).Events;

    /// <summary>
    /// <see cref="Observe"/>, and the nodes-created diagnostic of the call's outcome, which
    /// <c>fixtures/search-trace/README.md</c> step 5 compares with the node-creation events.
    /// </summary>
    /// <exception cref="SearchTraceFormatException">
    /// The scenario's state has a default ordering, which would stand in for the ordering the
    /// no-ordering run leaves out.
    /// </exception>
    public static (List<SearchEvent> Events, int NodesCreated) ObserveWithCount(SearchTraceCase traceCase, SearchTraceRun run)
    {
        var scenario = LoadScenario(traceCase.Scenario);
        if (scenario.InitialState.DefaultOrdering is not null)
        {
            throw new SearchTraceFormatException($"{traceCase.Name}: the scenario's state has a default ordering");
        }

        var events = new List<SearchEvent>();
        var applied = ScenarioLoader.ApplyOptions(traceCase.Name, scenario.Options, traceCase.Options);
        if (applied.Strategy is not BackwardStrategy backward)
        {
            throw new SearchTraceFormatException($"{traceCase.Name}: a forward search has no events to trace");
        }

        var options = applied with
        {
            Strategy = backward with { CandidateOrdering = run.CandidateOrdering },
            Observer = events.Add,
        };

        // CorpusTests checks the outcome. Here it supplies one number: the README requires the
        // node-creation events to equal the outcome's nodes created, however the call ended.
        var outcome = Planner.Plan(scenario.InitialState, scenario.Register().Value, scenario.Goal, options);
        return (events, (outcome.IsSuccess ? outcome.Value.Diagnostics : outcome.Error.Diagnostics).NodesCreated);
    }

    /// <summary>
    /// <see langword="null"/> when the number of node-creation events equals the outcome's nodes
    /// created, otherwise a message naming the case, the run and both numbers.
    /// </summary>
    public static string? CountMismatch(string name, int nodeCreationEvents, int nodesCreated) =>
        nodeCreationEvents == nodesCreated
            ? null
            : $"{name}: {nodeCreationEvents} node-creation events but nodesCreated is {nodesCreated}";

    /// <summary>
    /// Runs one case under one run; <see langword="null"/> when its events match and the count of
    /// node-creation events equals the outcome's nodes created, otherwise the message of the first
    /// check that fails (<see cref="CountMismatch"/> or <see cref="Mismatch"/>), which names the
    /// case and the run.
    /// </summary>
    public static string? Check(SearchTraceCase traceCase, SearchTraceRun run)
    {
        var name = $"{traceCase.Name} ({run.Label})";
        var (events, nodesCreated) = ObserveWithCount(traceCase, run);
        return CountMismatch(name, events.OfType<NodeCreated>().Count(), nodesCreated)
            ?? Mismatch(name, traceCase.Events, Encode(events));
    }

    /// <summary>
    /// Runs one case under both runs of <see cref="SearchTraceRun.All"/>; <see langword="null"/>
    /// when both match, otherwise the message of the first run that does not.
    /// </summary>
    public static string? Check(SearchTraceCase traceCase) =>
        SearchTraceRun.All.Select(run => Check(traceCase, run)).FirstOrDefault(static mismatch => mismatch is not null);

    /// <summary>
    /// <see langword="null"/> when the traces are equal, or a message naming the case and the first
    /// event that differs. Numbers compare by value, and the order of an event's fields is ignored.
    /// </summary>
    public static string? Mismatch(string name, IReadOnlyList<JsonElement> expected, IReadOnlyList<JsonElement> actual)
    {
        for (var i = 0; i < Math.Max(expected.Count, actual.Count); i++)
        {
            if (i >= expected.Count || i >= actual.Count || !JsonElement.DeepEquals(expected[i], actual[i]))
            {
                return $"{name}: event {i} differs: expected {Show(expected, i)}, got {Show(actual, i)}";
            }
        }

        return null;
    }

    private static string Show(IReadOnlyList<JsonElement> events, int index) =>
        index < events.Count ? JsonSerializer.Serialize(events[index], Display) : "no event";

    /// <summary>
    /// Encodes a trace as the README specifies. Throws on a kind the README has no encoding for, so
    /// a new kind cannot go unpinned.
    /// </summary>
    public static ImmutableArray<JsonElement> Encode(IEnumerable<SearchEvent> events)
    {
        var numbering = new VariableNumbering();
        return [.. events.Select(searchEvent => JsonSerializer.SerializeToElement(EncodeEvent(searchEvent, numbering)))];
    }

    // Fields are encoded in the README's order, which the renumbering depends on.
    private static JsonObject EncodeEvent(SearchEvent searchEvent, VariableNumbering numbering)
    {
        var json = new JsonObject();
        switch (searchEvent)
        {
            case NodeCreated created:
                json["created"] = created.Node;
                if (created.Parent is long parent)
                {
                    json["parent"] = parent;
                }

                switch (created.Move)
                {
                    case null:
                        break;
                    case Resolved resolved:
                        json["condition"] = numbering.Fact(resolved.Condition);
                        json["fact"] = resolved.Fact.ToString();
                        break;
                    case Regressed regressed:
                        json["condition"] = numbering.Fact(regressed.Condition);
                        json["operator"] = numbering.Applied(regressed.OperatorName, regressed.OperatorArguments);
                        json["supplied"] = Facts(regressed.Supplied, numbering);
                        break;
                    default:
                        throw NoEncoding(created.Move);
                }

                json["open"] = Facts(created.Open, numbering);
                json["g"] = created.G;
                json["h"] = created.H;
                json["planLength"] = created.PlanLength;
                break;
            case NodeExpanded expanded:
                json["expanded"] = expanded.Node;
                break;
            case PassStarted started:
                json["pass"] = started.MaxRevisits;
                json["iterations"] = started.Iterations;
                break;
            case ConditionSelected selected:
                json["selected"] = selected.Node;
                json["condition"] = numbering.Fact(selected.Condition);
                if (selected.Alternative)
                {
                    json["alternative"] = true;
                }

                break;
            case CandidateRejected rejected:
                json["rejected"] = rejected.Node;
                json["condition"] = numbering.Fact(rejected.Condition);
                _ = rejected.Candidate switch
                {
                    FactCandidate candidate => json["fact"] = candidate.Fact.ToString(),
                    OperatorCandidate candidate => json["operator"] = candidate.OperatorName,
                    _ => throw NoEncoding(rejected.Candidate),
                };
                EncodeReason(json, rejected.Reason, numbering);
                break;
            case SolutionAccepted accepted:
                json["accepted"] = accepted.Node;
                break;
            case SolutionSkipped skipped:
                json["skipped"] = skipped.Node;
                json["operator"] = skipped.Ungrounded.SchemaName;
                json["symbol"] = skipped.Ungrounded.OffendingSymbol;
                break;
            default:
                throw NoEncoding(searchEvent);
        }

        return json;
    }

    private static void EncodeReason(JsonObject json, RejectionReason reason, VariableNumbering numbering)
    {
        switch (reason)
        {
            case DeletesNeeded deletes:
                json["reason"] = "deletesNeeded";
                json["collision"] = numbering.Fact(deletes.Fact);
                break;
            case ViolatesConstraint violates:
                json["reason"] = "violatesConstraint";
                json["collision"] = numbering.Fact(violates.Fact);
                break;
            case BreaksLimit breaks:
                // A limit's variables are its own, so it is written as the model states it.
                json["reason"] = "breaksLimit";
                json["limit"] = breaks.Limit.ToString();
                json["conditions"] = Facts(breaks.Conditions, numbering);
                break;
            case PlanLengthLimit:
                json["reason"] = "planLengthLimit";
                break;
            default:
                throw NoEncoding(reason);
        }
    }

    private static JsonArray Facts(IEnumerable<Fact> facts, VariableNumbering numbering) =>
        [.. facts.Select(fact => (JsonNode)numbering.Fact(fact))];

    private static NotSupportedException NoEncoding(object value) => new($"no encoding for {value}");

    private sealed class CaseDto
    {
        public string? Scenario { get; set; }

        public string? Description { get; set; }

        public ScenarioLoader.OptionsDto? Options { get; set; }

        public JsonElement[]? Events { get; set; }
    }
}

/// <summary>
/// Renumbers variables by first appearance, per name: <c>?t</c>, <c>?t'1</c>, <c>?t'2</c>. Their
/// real generations are process-wide, so they differ between runs.
/// </summary>
internal sealed class VariableNumbering
{
    private readonly Dictionary<string, List<int>> _generations = new(StringComparer.Ordinal);

    /// <summary>The display form of <paramref name="fact"/>, with its variables renumbered.</summary>
    public string Fact(Fact fact) => Applied(fact.Functor, fact.Arguments);

    /// <summary><paramref name="name"/> with its arguments, or alone when it has none.</summary>
    public string Applied(string name, ImmutableArray<Term> arguments) =>
        arguments.IsEmpty ? name : $"{name}({string.Join(", ", arguments.Select(Term))})";

    private string Term(Term term)
    {
        if (term is not Variable variable)
        {
            return term.ToString();
        }

        if (!_generations.TryGetValue(variable.Name, out var seen))
        {
            _generations[variable.Name] = seen = [];
        }

        var index = seen.IndexOf(variable.Generation);
        if (index < 0)
        {
            index = seen.Count;
            seen.Add(variable.Generation);
        }

        return index == 0 ? $"?{variable.Name}" : $"?{variable.Name}'{index}";
    }
}