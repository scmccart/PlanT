using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;

using Planter.Goals;
using Planter.Language;
using Planter.Numbers;
using Planter.Operators;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

namespace Planter.Tests.Language;

/// <summary>
/// A language conformance case failed. Either the implementation disagrees with the case, or the
/// case breaks the format of <c>fixtures/language/README.md</c>; the message of the second kind
/// starts with <c>malformed:</c>.
/// </summary>
public sealed class ConformanceException : Exception
{
    /// <summary>Creates a failure with no message.</summary>
    public ConformanceException()
    {
    }

    /// <summary>Creates a failure with the given message.</summary>
    public ConformanceException(string message)
        : base(message)
    {
    }

    /// <summary>Creates a failure with the given message, caused by <paramref name="innerException"/>.</summary>
    public ConformanceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The cases found under a conformance root, and every file that could not be paired into one.</summary>
internal sealed record ConformanceCases(
    ImmutableArray<string> Load,
    ImmutableArray<string> Write,
    ImmutableArray<string> Problems);

/// <summary>
/// Runs the shared language conformance cases (<c>fixtures/language/README.md</c>) against
/// <see cref="DocumentLoader"/> and <see cref="DocumentWriter"/>. Every check fails by throwing
/// <see cref="ConformanceException"/>; a case the runner does not understand is never skipped.
/// </summary>
internal static class ConformanceRunner
{
    private const string CanonicalSuffix = ".canonical.plant";
    private const string PlantSuffix = ".plant";
    private const string JsonSuffix = ".json";

    // Strict UTF-8 that keeps a byte order mark: skipping a leading U+FEFF is the loader's job.
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly Dictionary<string, LoadErrorKind> LoadErrorKinds =
        Enum.GetValues<LoadErrorKind>().ToDictionary(static kind => kind.Name(), StringComparer.Ordinal);

    private static readonly Dictionary<string, WriteErrorKind> WriteErrorKinds =
        Enum.GetValues<WriteErrorKind>().ToDictionary(static kind => kind.Name(), StringComparer.Ordinal);

    /// <summary>The shared suite as linked into the test output (see <c>Planter.Tests.csproj</c>).</summary>
    public static string Root { get; } = Path.Combine(AppContext.BaseDirectory, "SharedFixtures", "language");

    // --- Discovery -------------------------------------------------------------------------------

    /// <summary>Finds the load and write cases under <paramref name="root"/>, sorted by name.</summary>
    public static ConformanceCases Discover(string root)
    {
        var problems = new List<string>();
        var load = DiscoverLoad(Path.Combine(root, "load"), problems);
        var write = DiscoverWrite(Path.Combine(root, "write"), problems);
        return new ConformanceCases(load, write, [.. problems]);
    }

    private static ImmutableArray<string> DiscoverLoad(string directory, List<string> problems)
    {
        if (!Directory.Exists(directory))
        {
            problems.Add($"load/: the directory '{directory}' does not exist");
            return [];
        }

        var json = new HashSet<string>(StringComparer.Ordinal);
        var plant = new HashSet<string>(StringComparer.Ordinal);
        var canonical = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateDirectories(directory))
        {
            problems.Add($"load/{Path.GetFileName(path)}: a directory where only case files belong");
        }

        foreach (var path in Directory.EnumerateFiles(directory))
        {
            var file = Path.GetFileName(path);
            if (file.EndsWith(CanonicalSuffix, StringComparison.Ordinal))
            {
                canonical.Add(file[..^CanonicalSuffix.Length]);
            }
            else if (file.EndsWith(PlantSuffix, StringComparison.Ordinal))
            {
                plant.Add(file[..^PlantSuffix.Length]);
            }
            else if (file.EndsWith(JsonSuffix, StringComparison.Ordinal))
            {
                json.Add(file[..^JsonSuffix.Length]);
            }
            else
            {
                problems.Add($"load/{file}: not a .json, .plant, or .canonical.plant file");
            }
        }

        var cases = ImmutableArray.CreateBuilder<string>();
        foreach (var name in json.Concat(plant).Concat(canonical).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            switch (json.Contains(name), plant.Contains(name))
            {
                case (true, true):
                    cases.Add(name);
                    break;
                case (true, false):
                    problems.Add($"load/{name}.json: there is no load/{name}.plant beside it");
                    break;
                case (false, true):
                    problems.Add($"load/{name}.plant: there is no load/{name}.json beside it");
                    break;
                default:
                    problems.Add($"load/{name}.canonical.plant: there is no load/{name}.json or load/{name}.plant beside it");
                    break;
            }
        }

        return cases.ToImmutable();
    }

    private static ImmutableArray<string> DiscoverWrite(string directory, List<string> problems)
    {
        if (!Directory.Exists(directory))
        {
            problems.Add($"write/: the directory '{directory}' does not exist");
            return [];
        }

        foreach (var path in Directory.EnumerateDirectories(directory))
        {
            problems.Add($"write/{Path.GetFileName(path)}: a directory where only case files belong");
        }

        var cases = new List<string>();
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            var file = Path.GetFileName(path);
            if (file.EndsWith(JsonSuffix, StringComparison.Ordinal))
            {
                cases.Add(file[..^JsonSuffix.Length]);
            }
            else
            {
                problems.Add($"write/{file}: not a .json file");
            }
        }

        return [.. cases.Order(StringComparer.Ordinal)];
    }

    // --- Running cases from files ----------------------------------------------------------------

    /// <summary>Runs the load case <paramref name="name"/> found under <paramref name="root"/>.</summary>
    public static void RunLoadCaseFiles(string root, string name)
    {
        var directory = Path.Combine(root, "load");
        Labelled($"load/{name}.json", () =>
        {
            var canonicalPath = Path.Combine(directory, name + CanonicalSuffix);
            RunLoadCase(
                name,
                ReadText(Path.Combine(directory, name + JsonSuffix)),
                ReadText(Path.Combine(directory, name + PlantSuffix)),
                File.Exists(canonicalPath) ? ReadText(canonicalPath) : null);
        });
    }

    /// <summary>Runs the write case <paramref name="name"/> found under <paramref name="root"/>.</summary>
    public static void RunWriteCaseFile(string root, string name) =>
        Labelled($"write/{name}.json", () => RunWriteCase(name, ReadText(Path.Combine(root, "write", name + JsonSuffix))));

    private static void Labelled(string file, Action run)
    {
        try
        {
            run();
        }
        catch (ConformanceException failure)
        {
            throw new ConformanceException($"{file}: {failure.Message}", failure);
        }
    }

    // A file's bytes decoded as UTF-8, with any byte order mark kept (File.ReadAllText strips one).
    private static string ReadText(string path)
    {
        try
        {
            return StrictUtf8.GetString(File.ReadAllBytes(path));
        }
        catch (DecoderFallbackException exception)
        {
            throw Malformed($"'{Path.GetFileName(path)}' is not UTF-8: {exception.Message}");
        }
    }

    // --- Load cases ------------------------------------------------------------------------------

    /// <summary>
    /// Runs one load case: <paramref name="json"/> is its expectation, <paramref name="source"/>
    /// the text handed to the loader, and <paramref name="canonical"/> its <c>.canonical.plant</c>
    /// text, if it has one.
    /// </summary>
    public static void RunLoadCase(string name, string json, string source, string? canonical)
    {
        var root = Fields(ParseJson(json), "the case", ["name", "expect"], ["description"]);
        CheckNameAndDescription(root, name);
        var expect = root["expect"];
        switch (ExpectationKind(expect))
        {
            case "document":
                RunDocumentExpectation(expect, source, canonical);
                break;
            case "errors":
                RunErrorsExpectation(expect, source, canonical);
                break;
            case var other:
                throw Malformed($"expect.kind '{other}' is neither \"document\" nor \"errors\"");
        }
    }

    private static void RunDocumentExpectation(JsonElement expect, string source, string? canonical)
    {
        var fields = Fields(expect, "expect", ["kind", "facts", "operators", "goals"], ["limits"]);
        if (canonical == source)
        {
            throw Malformed("the .canonical.plant matches the source byte for byte; delete it");
        }

        var terms = new CaseTerms(writeCase: false);
        var facts = GroundFacts(fields["facts"], "expect.facts", terms);
        var limits = Limits(fields, "expect.limits", terms);
        var operators = Items(fields["operators"], "expect.operators")
            .Select(item => Operator(item.Element, item.Where, terms, writeCase: false))
            .ToList();
        var goals = Items(fields["goals"], "expect.goals")
            .Select(item => ReadGoal(item.Element, item.Where, terms))
            .ToList();

        var loaded = DocumentLoader.Load(source);
        if (!loaded.IsSuccess)
        {
            throw Fail($"expected a document, but loading failed: {loaded.Error}");
        }

        var document = loaded.Value;
        CheckDocument(document, facts, limits, operators, goals);

        var written = DocumentWriter.Write(document);
        if (!written.IsSuccess)
        {
            throw Fail($"writing the loaded document failed: {written.Error}");
        }

        var expectedText = canonical ?? source;
        if (written.Value != expectedText)
        {
            throw Fail(
                $"the written text differs from {(canonical is null ? "the source" : "the .canonical.plant")}\n"
                + $"expected: {Quote(expectedText)}\n     got: {Quote(written.Value)}");
        }

        CheckReload(written.Value, document);
    }

    private static void RunErrorsExpectation(JsonElement expect, string source, string? canonical)
    {
        var fields = Fields(expect, "expect", ["kind", "phase", "errors"]);
        if (canonical is not null)
        {
            throw Malformed("an errors case has a .canonical.plant");
        }

        var phase = String(fields["phase"], "expect.phase") switch
        {
            "syntax" => LoadPhase.Syntax,
            "semantic" => LoadPhase.Semantic,
            var other => throw Malformed($"expect.phase '{other}' is neither \"syntax\" nor \"semantic\""),
        };

        var expected = new List<(LoadErrorKind Kind, int Line, int Column)>();
        foreach (var (element, where) in Items(fields["errors"], "expect.errors"))
        {
            var error = Fields(element, where, ["kind", "line", "column"]);
            var name = String(error["kind"], where + ".kind");
            if (!LoadErrorKinds.TryGetValue(name, out var kind))
            {
                throw Malformed($"{where}.kind '{name}' is not a load error kind");
            }

            if (kind.Phase() != phase)
            {
                throw Malformed($"{where}.kind {name} is a {PhaseName(kind.Phase())} kind in a {PhaseName(phase)} case");
            }

            expected.Add((kind, Position(error["line"], where + ".line"), Position(error["column"], where + ".column")));
        }

        if (phase == LoadPhase.Syntax && expected.Count != 1)
        {
            throw Malformed($"a syntax case lists exactly one error, this one lists {expected.Count}");
        }

        if (phase == LoadPhase.Semantic && expected.Count == 0)
        {
            throw Malformed("a semantic case lists at least one error");
        }

        for (var index = 1; index < expected.Count; index++)
        {
            if (CompareErrors(expected[index - 1], expected[index]) >= 0)
            {
                throw Malformed("the errors are not sorted by line, column, and kind name (or repeat one)");
            }
        }

        var loaded = DocumentLoader.Load(source);
        if (loaded.IsSuccess)
        {
            throw Fail($"expected {PhaseName(phase)} errors, but loading succeeded");
        }

        var actual = loaded.Error.Select(static error => (error.Kind, error.Line, error.Column)).ToList();
        if (loaded.Error.Phase != phase || !actual.SequenceEqual(expected))
        {
            throw Fail(
                $"expected {PhaseName(phase)} errors {DescribeErrors(expected)}\n"
                + $"     got {PhaseName(loaded.Error.Phase)} errors {DescribeErrors(actual)}\n"
                + $"(messages: {loaded.Error})");
        }
    }

    private static int CompareErrors((LoadErrorKind Kind, int Line, int Column) a, (LoadErrorKind Kind, int Line, int Column) b)
    {
        var byLine = a.Line.CompareTo(b.Line);
        if (byLine != 0)
        {
            return byLine;
        }

        var byColumn = a.Column.CompareTo(b.Column);
        return byColumn != 0 ? byColumn : string.CompareOrdinal(a.Kind.Name(), b.Kind.Name());
    }

    private static string DescribeErrors(IEnumerable<(LoadErrorKind Kind, int Line, int Column)> errors) =>
        $"[{string.Join(", ", errors.Select(static error => $"{error.Kind.Name()}@{error.Line}:{error.Column}"))}]";

    private static string PhaseName(LoadPhase phase) => phase == LoadPhase.Syntax ? "syntax" : "semantic";

    private static void CheckDocument(
        Document document,
        IReadOnlyList<GroundFact> facts,
        IReadOnlyList<Limit> limits,
        IReadOnlyList<ExpectedOperator> operators,
        IReadOnlyList<ExpectedGoal> goals)
    {
        // Facts compare as a set.
        var expectedState = State.From(facts);
        if (!document.State.Equals(expectedState))
        {
            var missing = facts.Where(fact => !document.State.Contains(fact));
            var extra = document.State.Facts.Where(fact => !expectedState.Contains(fact));
            throw Fail($"the initial state differs: missing [{string.Join(", ", missing)}], unexpected [{string.Join(", ", extra)}]");
        }

        // Limits compare in order.
        if (!document.Schemas.Limits.SequenceEqual(limits))
        {
            throw Fail(
                $"the limits differ\nexpected: [{string.Join("; ", limits)}]\n     got: [{string.Join("; ", document.Schemas.Limits)}]");
        }

        // Operators compare in order, field by field: schema equality excludes the cost.
        var schemas = document.Schemas.Schemas;
        if (schemas.Count != operators.Count)
        {
            throw Fail($"expected {operators.Count} operators, got {schemas.Count}");
        }

        for (var index = 0; index < schemas.Count; index++)
        {
            var schema = schemas[index];
            var expected = operators[index];
            var matches = schema.Name == expected.Name
                && schema.Parameters.SequenceEqual(expected.Parameters)
                && schema.Cost is StaticCost actual && expected.Cost is StaticCost wanted && actual.Value == wanted.Value
                && schema.Preconditions.SequenceEqual(expected.Needs)
                && schema.Comparisons.SequenceEqual(expected.Comparisons)
                && schema.AddList.SequenceEqual(expected.Adds)
                && schema.DeleteList.SequenceEqual(expected.Drops);
            if (!matches)
            {
                throw Fail(
                    $"operator {index} differs\nexpected: {expected}\n     got: {schema} with {DescribeCost(schema.Cost)}");
            }
        }

        // Goals compare in order, with their names.
        if (document.Goals.Length != goals.Count)
        {
            throw Fail($"expected {goals.Count} goals, got {document.Goals.Length}");
        }

        for (var index = 0; index < goals.Count; index++)
        {
            var goal = document.Goals[index];
            if (goal.Name != goals[index].Name || !goal.Goal.Equals(goals[index].Goal))
            {
                throw Fail($"goal {index} differs\nexpected: {goals[index]}\n     got: {goal}");
            }
        }
    }

    // --- Write cases -----------------------------------------------------------------------------

    /// <summary>Runs one write case, whose file holds <paramref name="json"/>.</summary>
    public static void RunWriteCase(string name, string json)
    {
        var root = Fields(ParseJson(json), "the case", ["name", "document", "expect"], ["description"]);
        CheckNameAndDescription(root, name);
        var expect = root["expect"];
        var expectationKind = ExpectationKind(expect);
        var expectedText = expectationKind == "text"
            ? String(Fields(expect, "expect", ["kind", "text"])["text"], "expect.text")
            : null;
        var expectedErrorKind = expectationKind == "writeError"
            ? String(Fields(expect, "expect", ["kind", "errorKind"])["errorKind"], "expect.errorKind")
            : null;
        var document = BuildDocument(root["document"], new CaseTerms(writeCase: true));

        switch (expectationKind)
        {
            case "text":
                {
                    var expected = expectedText!;
                    var written = DocumentWriter.Write(document);
                    if (!written.IsSuccess)
                    {
                        throw Fail($"expected text, but writing failed: {written.Error}");
                    }

                    if (written.Value != expected)
                    {
                        throw Fail($"the written text differs\nexpected: {Quote(expected)}\n     got: {Quote(written.Value)}");
                    }

                    CheckReload(written.Value, document);
                    break;
                }

            case "writeError":
                {
                    var kindName = expectedErrorKind!;
                    if (!WriteErrorKinds.TryGetValue(kindName, out var expected))
                    {
                        throw Malformed($"expect.errorKind '{kindName}' is not a write error kind");
                    }

                    var written = DocumentWriter.Write(document);
                    if (written.IsSuccess)
                    {
                        throw Fail($"expected {expected.Name()}, but writing succeeded: {Quote(written.Value)}");
                    }

                    if (written.Error.Kind != expected)
                    {
                        throw Fail($"expected {expected.Name()}, got {written.Error}");
                    }

                    break;
                }

            case var other:
                throw Malformed($"expect.kind '{other}' is neither \"text\" nor \"writeError\"");
        }
    }

    // A write case's document, built through the public API; a document it rejects is malformed.
    private static Document BuildDocument(JsonElement element, CaseTerms terms)
    {
        var fields = Fields(element, "document", ["facts", "operators", "goals"], ["limits"]);
        var facts = GroundFacts(fields["facts"], "document.facts", terms);
        var schemas = Items(fields["operators"], "document.operators")
            .Select(item =>
            {
                var expected = Operator(item.Element, item.Where, terms, writeCase: true);
                return Construct(
                    () => new OperatorSchema(expected.Name, expected.Parameters, expected.Needs, [], expected.Drops, expected.Cost)
                        .WithComparisons(expected.Comparisons)
                        .WithAddList(expected.Adds),
                    item.Where);
            })
            .ToList();
        var schemaSet = SchemaSet.Create(schemas, Limits(fields, "document.limits", terms));
        if (!schemaSet.IsSuccess)
        {
            throw Malformed($"the API rejects the schemas: {string.Join("; ", schemaSet.Error)}");
        }

        var goals = Items(fields["goals"], "document.goals")
            .Select(item =>
            {
                var expected = ReadGoal(item.Element, item.Where, terms);
                return expected.Name is null
                    ? NamedGoal.Anonymous(expected.Goal)
                    : Construct(() => NamedGoal.Named(expected.Name, expected.Goal), item.Where + ".name");
            })
            .ToList();
        var document = Document.Create(State.From(facts), schemaSet.Value, goals);
        return document.IsSuccess
            ? document.Value
            : throw Malformed($"the API rejects the document: {document.Error.Message}");
    }

    // --- Shared checks ---------------------------------------------------------------------------

    private static void CheckReload(string text, Document document)
    {
        var reloaded = DocumentLoader.Load(text);
        if (!reloaded.IsSuccess)
        {
            throw Fail($"the written text failed to load: {reloaded.Error}");
        }

        if (!reloaded.Value.Equals(document))
        {
            throw Fail("the written text loads to another document");
        }
    }

    private static void CheckNameAndDescription(Dictionary<string, JsonElement> root, string name)
    {
        var caseName = String(root["name"], "name");
        if (caseName != name)
        {
            throw Malformed($"the case's name is '{caseName}' but its file's base name is '{name}'");
        }

        if (root.TryGetValue("description", out var description))
        {
            String(description, "description");
        }
    }

    private static string ExpectationKind(JsonElement expect)
    {
        if (expect.ValueKind != JsonValueKind.Object)
        {
            throw Malformed($"expect must be an object, got {Describe(expect)}");
        }

        return expect.TryGetProperty("kind", out var kind)
            ? String(kind, "expect.kind")
            : throw Malformed("expect is missing the required property 'kind'");
    }

    private static string DescribeCost(ActionCost cost) => cost switch
    {
        StaticCost value => $"cost {value.Value.Value.ToString("R", CultureInfo.InvariantCulture)}",
        _ => "a host-computed cost",
    };

    private static string Quote(string text) => JsonSerializer.Serialize(text);

    private static ConformanceException Fail(string detail) => new(detail);

    private static ConformanceException Malformed(string detail) => new("malformed: " + detail);

    private static T Construct<T>(Func<T> build, string where)
    {
        try
        {
            return build();
        }
        catch (ArgumentException exception)
        {
            throw Malformed($"the API rejects {where}: {exception.Message}");
        }
    }

    // --- Documents as data -----------------------------------------------------------------------

    private sealed record ExpectedOperator(
        string Name,
        ImmutableArray<Variable> Parameters,
        ActionCost Cost,
        ImmutableArray<Fact> Needs,
        ImmutableArray<Comparison> Comparisons,
        ImmutableArray<Effect> Adds,
        ImmutableArray<Fact> Drops)
    {
        public override string ToString() =>
            $"{Name}({string.Join(", ", Parameters)}) with {DescribeCost(Cost)}"
            + $" needs [{string.Join(", ", Needs)}] comparing [{string.Join(", ", Comparisons)}]"
            + $" adds [{string.Join(", ", Adds)}] drops [{string.Join(", ", Drops)}]";
    }

    private sealed record ExpectedGoal(string? Name, Goal Goal)
    {
        public override string ToString() =>
            $"{Name ?? "(anonymous)"} ?- {string.Join(", ", [.. Goal.Conditions, .. Goal.Comparisons.Cast<object>()])}";
    }

    private static ExpectedOperator Operator(JsonElement element, string where, CaseTerms terms, bool writeCase)
    {
        var fields = Fields(element, where, ["name", "parameters", "cost", "needs", "adds", "drops"], ["comparisons"]);
        var parameters = Items(fields["parameters"], where + ".parameters")
            .Select(item => Construct(() => new Variable(String(item.Element, item.Where)), item.Where))
            .ToImmutableArray();
        return new ExpectedOperator(
            String(fields["name"], where + ".name"),
            parameters,
            OperatorCost(fields["cost"], where + ".cost", writeCase),
            terms.Facts(fields["needs"], where + ".needs"),
            terms.Comparisons(fields, where),
            terms.Effects(fields["adds"], where + ".adds"),
            terms.Facts(fields["drops"], where + ".drops"));
    }

    private static ActionCost OperatorCost(JsonElement element, string where, bool writeCase)
    {
        if (element.ValueKind == JsonValueKind.Number)
        {
            var value = Number(element, where);
            return new StaticCost(Construct(() => new Cost(value), where));
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Malformed($"{where} must be a number or {{ \"host\": true }}, got {Describe(element)}");
        }

        if (!writeCase)
        {
            throw Malformed($"{where}: a host cost appears only in write cases");
        }

        var fields = Fields(element, where, ["host"]);
        return fields["host"].ValueKind == JsonValueKind.True
            ? new ComputedCost(static (_, _) => new Cost(0))
            : throw Malformed($"{where}: a host cost is written {{ \"host\": true }}");
    }

    private static ExpectedGoal ReadGoal(JsonElement element, string where, CaseTerms terms)
    {
        var fields = Fields(element, where, ["name", "conditions"], ["comparisons"]);
        var name = fields["name"].ValueKind == JsonValueKind.Null ? null : String(fields["name"], where + ".name");
        var conditions = terms.Facts(fields["conditions"], where + ".conditions");
        var comparisons = terms.Comparisons(fields, where);
        return new ExpectedGoal(name, Construct(() => Goal.WithComparisons(conditions, comparisons), where));
    }

    // The optional `limits` of a document: none when left out.
    private static List<Limit> Limits(Dictionary<string, JsonElement> document, string where, CaseTerms terms)
    {
        if (!document.TryGetValue("limits", out var element))
        {
            return [];
        }

        return Items(element, where)
            .Select(item =>
            {
                var fields = Fields(item.Element, item.Where, ["count", "key", "patterns"]);
                var count = fields["count"];
                if (count.ValueKind != JsonValueKind.Number || !count.TryGetInt32(out var value))
                {
                    throw Malformed($"{item.Where}.count must be an integer, got {Describe(count)}");
                }

                var key = Items(fields["key"], item.Where + ".key")
                    .Select(name => Construct(() => new Variable(String(name.Element, name.Where)), name.Where))
                    .ToList();
                return new Limit(value, key, terms.Facts(fields["patterns"], item.Where + ".patterns"));
            })
            .ToList();
    }

    // The facts of an initial state: ground, and none listed twice.
    private static List<GroundFact> GroundFacts(JsonElement element, string where, CaseTerms terms)
    {
        var seen = new HashSet<GroundFact>();
        var facts = new List<GroundFact>();
        var index = 0;
        foreach (var fact in terms.Facts(element, where))
        {
            if (!fact.TryGround(out var ground))
            {
                throw Malformed($"{where}[{index}]: the initial-state fact {fact} is not ground");
            }

            if (!seen.Add(ground))
            {
                throw Malformed($"{where}[{index}]: the fact {ground} is listed twice");
            }

            facts.Add(ground);
            index++;
        }

        return facts;
    }

    // Turns term objects into terms. In a write case it holds the one renaming every
    // `renamedVariable` goes through; in a load case `renamedVariable` is malformed.
    private sealed class CaseTerms(bool writeCase)
    {
        private readonly Renaming? _renaming = writeCase ? Renaming.CreateFresh() : null;

        public ImmutableArray<Fact> Facts(JsonElement element, string where) =>
            [.. Items(element, where).Select(item => Fact(item.Element, item.Where))];

        // The facts of `adds`, whose arguments may be sums.
        public ImmutableArray<Effect> Effects(JsonElement element, string where) =>
        [
            .. Items(element, where).Select(item =>
            {
                var fields = Fields(item.Element, item.Where, ["functor", "args"]);
                var functor = String(fields["functor"], item.Where + ".functor");
                EffectArgument[] arguments =
                [
                    .. Items(fields["args"], item.Where + ".args").Select(argument => IsSum(argument.Element)
                        ? EffectArgument.Of(Expression(argument.Element, argument.Where))
                        : EffectArgument.Of(Term(argument.Element, argument.Where))),
                ];
                return Construct(() => Effect.Of(functor, arguments), item.Where);
            }),
        ];

        // The optional `comparisons` of an operator or a goal: none when left out.
        public ImmutableArray<Comparison> Comparisons(Dictionary<string, JsonElement> owner, string where) =>
            !owner.TryGetValue("comparisons", out var element)
                ? []
                :
                [
                    .. Items(element, where + ".comparisons").Select(item =>
                    {
                        var fields = Fields(item.Element, item.Where, ["left", "relation", "right"]);
                        var relation = String(fields["relation"], item.Where + ".relation") switch
                        {
                            "<" => Relation.Less,
                            "<=" => Relation.AtMost,
                            ">" => Relation.Greater,
                            ">=" => Relation.AtLeast,
                            var other => throw Malformed($"{item.Where}.relation '{other}' is not a relation"),
                        };
                        return new Comparison(
                            Expression(fields["left"], item.Where + ".left"),
                            relation,
                            Expression(fields["right"], item.Where + ".right"));
                    }),
                ];

        private static bool IsSum(JsonElement element) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty("sum", out _);

        // An operand alone, or a sum.
        private Expression Expression(JsonElement element, string where)
        {
            if (!IsSum(element))
            {
                return Planter.Numbers.Expression.Of(Operand(element, where));
            }

            var at = where + ".sum";
            var sum = Fields(Fields(element, where, ["sum"])["sum"], at, ["first", "rest"]);
            var expression = Planter.Numbers.Expression.Of(Operand(sum["first"], at + ".first"));
            foreach (var (next, nextWhere) in Items(sum["rest"], at + ".rest"))
            {
                var fields = Fields(next, nextWhere, ["sign", "operand"]);
                var sign = String(fields["sign"], nextWhere + ".sign") switch
                {
                    "+" => Sign.Plus,
                    "-" => Sign.Minus,
                    var other => throw Malformed($"{nextWhere}.sign '{other}' is not a sign"),
                };
                expression = expression.Then(sign, Operand(fields["operand"], nextWhere + ".operand"));
            }

            return expression.IsSum ? expression : throw Malformed($"{at}: a sum has at least two operands");
        }

        private Operand Operand(JsonElement element, string where) => Term(element, where) switch
        {
            Variable variable => Planter.Numbers.Operand.Of(variable),
            Constant constant when Planter.Numbers.Number.From(constant) is { } number => Planter.Numbers.Operand.Of(number),
            var other => throw Malformed($"{where}: the operand {other} is not a number"),
        };

        private Fact Fact(JsonElement element, string where)
        {
            var fields = Fields(element, where, ["functor", "args"]);
            var functor = String(fields["functor"], where + ".functor");
            Term[] arguments = [.. Items(fields["args"], where + ".args").Select(item => Term(item.Element, item.Where))];
            return Construct(() => new Fact(functor, arguments), where);
        }

        private Term Term(JsonElement element, string where)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                throw Malformed($"{where} must be a term object, got {Describe(element)}");
            }

            var properties = element.EnumerateObject().ToList();
            if (properties.Count != 1)
            {
                throw Malformed($"{where} is a term object with {properties.Count} keys; a term has exactly one");
            }

            var (key, value) = (properties[0].Name, properties[0].Value);
            var at = $"{where}.{key}";
            return key switch
            {
                "variable" => Construct(() => new Variable(String(value, at)), at),
                "renamedVariable" => _renaming is null
                    ? throw Malformed($"{at}: renamedVariable appears only in write cases")
                    : _renaming.Rename(Construct(() => new Variable(String(value, at)), at)),
                "string" => Construct(() => new StringConstant(String(value, at)), at),
                "long" => long.TryParse(String(value, at), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer)
                    ? new LongConstant(integer)
                    : throw Malformed($"{at} '{String(value, at)}' is not a 64-bit integer"),
                "double" => Construct(() => new DoubleConstant(Number(value, at)), at),
                "bool" => value.ValueKind switch
                {
                    JsonValueKind.True => new BoolConstant(true),
                    JsonValueKind.False => new BoolConstant(false),
                    _ => throw Malformed($"{at} must be true or false, got {Describe(value)}"),
                },
                "sum" => throw Malformed($"{where}: a sum appears only in adds and in a comparison"),
                _ => throw Malformed($"{where} has the unknown term key '{key}'"),
            };
        }
    }

    // --- Strict JSON -----------------------------------------------------------------------------

    private static JsonElement ParseJson(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException exception)
        {
            throw Malformed($"the file does not parse as JSON: {exception.Message}");
        }
    }

    // An object's properties, rejecting any unknown, repeated, or missing one.
    private static Dictionary<string, JsonElement> Fields(
        JsonElement element,
        string where,
        ReadOnlySpan<string> required,
        ReadOnlySpan<string> optional = default)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw Malformed($"{where} must be an object, got {Describe(element)}");
        }

        var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!required.Contains(property.Name) && !optional.Contains(property.Name))
            {
                throw Malformed($"{where} has an unknown property '{property.Name}'");
            }

            if (!fields.TryAdd(property.Name, property.Value))
            {
                throw Malformed($"{where} repeats the property '{property.Name}'");
            }
        }

        foreach (var name in required)
        {
            if (!fields.ContainsKey(name))
            {
                throw Malformed($"{where} is missing the required property '{name}'");
            }
        }

        return fields;
    }

    private static IEnumerable<(JsonElement Element, string Where)> Items(JsonElement element, string where) =>
        element.ValueKind == JsonValueKind.Array
            ? element.EnumerateArray().Select((item, index) => (item, $"{where}[{index}]"))
            : throw Malformed($"{where} must be an array, got {Describe(element)}");

    private static string String(JsonElement element, string where) =>
        element.ValueKind == JsonValueKind.String
            ? element.GetString()!
            : throw Malformed($"{where} must be a string, got {Describe(element)}");

    private static double Number(JsonElement element, string where) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var value)
            ? value
            : throw Malformed($"{where} must be a finite number, got {Describe(element)}");

    private static int Position(JsonElement element, string where) =>
        element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var value) && value >= 1
            ? value
            : throw Malformed($"{where} must be an integer of at least 1 (lines and columns start at 1), got {Describe(element)}");

    private static string Describe(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "an object",
        JsonValueKind.Array => "an array",
        JsonValueKind.String => $"the string {element.GetRawText()}",
        JsonValueKind.Number => $"the number {element.GetRawText()}",
        JsonValueKind.True or JsonValueKind.False => element.GetRawText(),
        _ => "null",
    };
}