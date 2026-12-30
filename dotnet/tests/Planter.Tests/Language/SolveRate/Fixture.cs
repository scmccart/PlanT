using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

using Planter.Language;
using Planter.Numbers;
using Planter.Planning;
using Planter.Terms;

namespace Planter.Tests.Language.SolveRate;

/// <summary>One file of the fixture: its name within its folder and its bytes.</summary>
internal sealed record FixtureFile(string Name, ImmutableArray<byte> Bytes);

/// <summary>One folder at the top of the fixture: a type and what is in it.</summary>
/// <param name="Name">The folder's name, which is the type.</param>
/// <param name="Files">The files directly in it.</param>
/// <param name="Folders">The names of the folders directly in it; a type folder should hold none.</param>
internal sealed record TypeFolder(string Name, ImmutableArray<FixtureFile> Files, ImmutableArray<string> Folders);

/// <summary>What the fixture folder holds, read once.</summary>
internal sealed record FixtureSnapshot(ImmutableArray<FixtureFile> Files, ImmutableArray<TypeFolder> Folders);

/// <summary>The two limits every planning call runs under.</summary>
internal sealed record Bounds(int MaxIterations, int MaxNodesCreated);

/// <summary>The planner options a configuration may set in this port.</summary>
/// <param name="Strategy">The search the calls run; <see langword="null"/> leaves the library's default.</param>
/// <param name="MaxPlanLength">A limit on the plan's length, which is not one of the bounds.</param>
/// <param name="BranchOverTiedConditions">A setting of the backward strategy, set only beside it.</param>
internal sealed record ConfigurationOptions(
    PlanningStrategy? Strategy = null,
    int? MaxPlanLength = null,
    bool? BranchOverTiedConditions = null);

/// <summary>One way of calling the planner.</summary>
internal sealed record Configuration(string Name, ConfigurationOptions Options);

/// <summary>What the reference says of a measured goal.</summary>
internal enum Answer
{
    Solvable,
    Impossible,
    HoldsAtStart,
}

/// <summary>One entry of a reference file.</summary>
/// <param name="Goal">One to three pool names, in pool order.</param>
/// <param name="Answer">What an exhaustive search says of the goal.</param>
/// <param name="LeastCost">The least cost of a plan; present only for a solvable goal.</param>
internal sealed record ReferenceGoal(ImmutableArray<string> Goal, Answer Answer, long? LeastCost = null);

/// <summary>A world with its reference and, when it has a sound one, its baseline.</summary>
/// <param name="World"><c>&lt;problem&gt;.&lt;model&gt;</c>.</param>
/// <param name="Type">The folder the world is in.</param>
/// <param name="Problem">The problem, from the file name.</param>
/// <param name="Model">The model, from the file name.</param>
/// <param name="Text">The world's Planter language text.</param>
/// <param name="UsesNumbers">
/// Whether an operator holds a comparison or a sum, so that a strategy may refuse the world.
/// </param>
/// <param name="Goals">One entry for each measured goal, in goal order.</param>
/// <param name="Baseline">
/// The goals each recorded configuration solves; <see langword="null"/> when the file is missing or
/// malformed.
/// </param>
internal sealed record WorldCase(
    string World,
    string Type,
    string Problem,
    string Model,
    string Text,
    bool UsesNumbers,
    ImmutableArray<ReferenceGoal> Goals,
    ImmutableDictionary<string, ImmutableArray<ImmutableArray<string>>>? Baseline);

/// <summary>Everything a run measures. <c>Worlds</c> is ordered by type and then by world name.</summary>
internal sealed record Measurement(
    Bounds Bounds,
    ImmutableArray<Configuration> Configurations,
    ImmutableArray<WorldCase> Worlds);

/// <summary>What reading the fixture found. Every fault is a sentence naming a file, and fails the run.</summary>
/// <param name="Measurement">
/// Absent when a fault leaves something that cannot be measured or counted: the bounds, the
/// configurations, a world, or a reference. A baseline or a stray file does not, so a search with no
/// sound baseline still gets a summary.
/// </param>
/// <param name="Faults">Every missing or malformed file.</param>
internal sealed record FixtureReading(Measurement? Measurement, ImmutableArray<string> Faults);

/// <summary>
/// The solve-rate fixture as a value: reading a snapshot of <c>fixtures/solve-rate/</c> into the
/// things a run measures, and naming every file that is missing or malformed. It follows
/// <c>fixtures/solve-rate/README.md</c>. Everything here is a pure function of a
/// <see cref="FixtureSnapshot"/>; reading the folder is the shell's job.
/// </summary>
/// <remarks>
/// It does not repeat the three world rules or the rules for the models of one problem, which the
/// solve-rate tool's <c>check</c> enforces in continuous integration.
/// </remarks>
internal static class Fixture
{
    private const string Default = "default";
    private const string PlantSuffix = ".plant";
    private const string ReferenceSuffix = ".reference.json";
    private const string BaselineSuffix = ".baseline.json";

    /// <summary>The solve-rate tool's host-strategy results. The tool checks them; a runner does not read them.</summary>
    private const string StrategiesSuffix = ".strategies.json";

    /// <summary>The largest whole number every port holds exactly.</summary>
    private const long MaxWholeNumber = (1L << 53) - 1;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly JsonDocumentOptions StrictJson = new() { AllowDuplicateProperties = false };

    /// <summary>
    /// The bounds are shared, and the ground-step limit, the clock and the candidate ordering are
    /// never set.
    /// </summary>
    private static readonly ImmutableHashSet<string> FixedOptions =
        ["maxIterations", "maxNodesCreated", "maxGroundSteps", "timeoutMs", "candidateOrdering"];

    private static readonly ImmutableHashSet<string> TopFiles =
        ["README.md", "bounds.json", "configurations.json"];

    /// <summary>A measured goal as a failure message and a lookup key show it.</summary>
    public static string GoalText(ImmutableArray<string> goal) =>
        "[" + string.Join(", ", goal.Select(static name => "\"" + name + "\"")) + "]";

    /// <summary>
    /// Every combination of one to three of the positions <c>0</c> to <c>count - 1</c>: by size, and
    /// within one size in the order of the positions compared one by one.
    /// </summary>
    public static IEnumerable<ImmutableArray<int>> Combinations(int count)
    {
        for (var size = 1; size <= Math.Min(3, count); size++)
        {
            foreach (var chosen in Extend([], 0, size, count))
            {
                yield return chosen;
            }
        }
    }

    private static IEnumerable<ImmutableArray<int>> Extend(ImmutableArray<int> chosen, int from, int size, int count)
    {
        if (chosen.Length == size)
        {
            yield return chosen;
            yield break;
        }

        for (var position = from; position < count; position++)
        {
            foreach (var found in Extend(chosen.Add(position), position + 1, size, count))
            {
                yield return found;
            }
        }
    }

    /// <summary>Reads the whole fixture, collecting every fault rather than stopping at the first.</summary>
    public static FixtureReading Read(FixtureSnapshot snapshot)
    {
        // Faults that leave no summary to write.
        var blocking = new List<string>();
        var faults = new List<string>();

        FixtureFile? Top(string name) => snapshot.Files.FirstOrDefault(file => file.Name == name);
        var bounds = Reading(blocking, "bounds.json", () => ReadBounds(Top("bounds.json")));
        var configurations = Reading(
            blocking, "configurations.json", () => ReadConfigurations(Top("configurations.json")));
        foreach (var file in snapshot.Files.Where(file => !TopFiles.Contains(file.Name)))
        {
            faults.Add($"{file.Name}: is not a file of the fixture");
        }

        var worlds = ImmutableArray.CreateBuilder<WorldCase>();
        foreach (var folder in snapshot.Folders.OrderBy(folder => folder.Name, StringComparer.Ordinal))
        {
            var type = folder.Name;
            if (!IsName(type))
            {
                blocking.Add($"{type}/: the folder's name is not of the form of a type");
            }

            faults.AddRange(folder.Folders.Select(inner => $"{type}/{inner}/: a type folder holds no folder"));

            var found = folder.Files
                .Select(WorldFile)
                .OfType<(string World, string Problem, string Model, FixtureFile File)>()
                .OrderBy(world => world.World, StringComparer.Ordinal)
                .ToList();
            var belonging = found
                .SelectMany(
                    world => new[] { PlantSuffix, ReferenceSuffix, BaselineSuffix, StrategiesSuffix },
                    (world, suffix) => world.World + suffix)
                .ToHashSet(StringComparer.Ordinal);
            faults.AddRange(folder.Files
                .Where(file => !belonging.Contains(file.Name))
                .Select(file => $"{type}/{file.Name}: belongs to no world"));

            foreach (var (world, problem, model, file) in found)
            {
                FixtureFile? Sibling(string suffix) =>
                    folder.Files.FirstOrDefault(other => other.Name == world + suffix);
                var text = Reading(blocking, $"{type}/{file.Name}", () => Decode(file.Bytes));
                var loaded = text is null
                    ? null
                    : Reading(blocking, $"{type}/{file.Name}", () => LoadWorld(text));
                var goals = Reading(
                    blocking,
                    $"{type}/{world}{ReferenceSuffix}",
                    () => (IReadOnlyList<ReferenceGoal>)ReadReference(Sibling(ReferenceSuffix), world, loaded?.Goals));
                var baseline = configurations is null || goals is null
                    ? null
                    : Reading(
                        faults,
                        $"{type}/{world}{BaselineSuffix}",
                        () => ReadBaseline(Sibling(BaselineSuffix), world, configurations, goals));
                if (text is not null && goals is not null)
                {
                    worlds.Add(new WorldCase(
                        world, type, problem, model, text, loaded?.UsesNumbers ?? false, [.. goals], baseline));
                }
            }
        }

        if (worlds.Count == 0 && blocking.Count == 0)
        {
            blocking.Add("the fixture holds no world");
        }

        var measurement = blocking.Count == 0 && bounds is not null && configurations is not null
            ? new Measurement(bounds, [.. configurations], worlds.ToImmutable())
            : null;
        return new FixtureReading(measurement, [.. blocking, .. faults]);
    }

    /// <summary>A fault found while decoding one file; thrown and caught inside this class only.</summary>
    private sealed class MalformedException(string message) : Exception(message);

    private static MalformedException Malformed(string detail) => new(detail);

    /// <summary>Runs <paramref name="read"/>, turning what it finds malformed into a fault naming <paramref name="path"/>.</summary>
    private static T? Reading<T>(List<string> faults, string path, Func<T> read)
        where T : class
    {
        try
        {
            return read();
        }
        catch (MalformedException error)
        {
            faults.Add($"{path}: {error.Message}");
            return null;
        }
    }

    private static string Decode(ImmutableArray<byte> bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes.AsSpan());
        }
        catch (DecoderFallbackException)
        {
            throw Malformed("is not UTF-8 text");
        }
    }

    private static JsonElement Json(FixtureFile? file)
    {
        if (file is null)
        {
            throw Malformed("is missing");
        }

        try
        {
            using var document = JsonDocument.Parse(Decode(file.Bytes), StrictJson);
            return document.RootElement.Clone();
        }
        catch (JsonException error)
        {
            throw Malformed($"malformed JSON: {error.Message}");
        }
    }

    private static Dictionary<string, JsonElement> Object(JsonElement value, string what) =>
        value.ValueKind == JsonValueKind.Object
            ? value.EnumerateObject().ToDictionary(property => property.Name, property => property.Value, StringComparer.Ordinal)
            : throw Malformed($"{what} is not an object");

    /// <summary>An object with exactly the named properties, and no other.</summary>
    private static Dictionary<string, JsonElement> Record(JsonElement value, string what, params ReadOnlySpan<string> names)
    {
        var entries = Object(value, what);
        foreach (var key in entries.Keys)
        {
            if (!names.Contains(key))
            {
                throw Malformed($"{what} holds the property '{key}', which the format does not define");
            }
        }

        foreach (var name in names)
        {
            if (!entries.ContainsKey(name))
            {
                throw Malformed($"{what} has no property '{name}'");
            }
        }

        return entries;
    }

    private static JsonElement.ArrayEnumerator List(JsonElement value, string what) =>
        value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : throw Malformed($"{what} is not a list");

    private static string String(JsonElement value, string what) =>
        value.ValueKind == JsonValueKind.String ? value.GetString()! : throw Malformed($"{what} is not a string");

    /// <summary>A whole number of 0 or more, written with digits only.</summary>
    private static long Count(JsonElement value, string what, long max = MaxWholeNumber)
    {
        if (value.ValueKind != JsonValueKind.Number || value.GetRawText().AsSpan().ContainsAnyExceptInRange('0', '9'))
        {
            throw Malformed($"{what} is not a whole number of 0 or more");
        }

        return long.TryParse(value.GetRawText(), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            && number <= max
                ? number
                : throw Malformed($"{what} is too large");
    }

    private static ImmutableArray<string> GoalNames(JsonElement value, string what) =>
        [.. List(value, what).Select(item => String(item, $"a name in {what}"))];

    private static Bounds ReadBounds(FixtureFile? file)
    {
        var entries = Record(Json(file), "the file", "maxIterations", "maxNodesCreated");
        return new Bounds(
            (int)Count(entries["maxIterations"], "'maxIterations'", int.MaxValue),
            (int)Count(entries["maxNodesCreated"], "'maxNodesCreated'", int.MaxValue));
    }

    /// <summary>Words of lowercase letters and digits joined by <c>-</c>.</summary>
    private static bool IsName(string name) =>
        name.Split('-').All(word => word.Length > 0 && word.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)));

    /// <summary>The world a file is, when its name is <c>&lt;problem&gt;.&lt;model&gt;.plant</c>.</summary>
    private static (string World, string Problem, string Model, FixtureFile File)? WorldFile(FixtureFile file)
    {
        var parts = file.Name.Split('.');
        return parts is [var problem, var model, "plant"] && IsName(problem) && IsName(model)
            ? ($"{problem}.{model}", problem, model, file)
            : null;
    }

    private static ConfigurationOptions ReadOptions(string name, Dictionary<string, JsonElement> entries)
    {
        var options = new ConfigurationOptions();
        foreach (var (option, value) in entries)
        {
            var what = $"configuration '{name}', option '{option}'";
            if (name == Default)
            {
                throw Malformed($"{what}: '{Default}' sets no option");
            }

            if (FixedOptions.Contains(option))
            {
                throw Malformed($"{what}: no configuration may set it");
            }

            options = option switch
            {
                "strategy" => options with { Strategy = ReadStrategy(String(value, what), what) },
                "maxPlanLength" => options with { MaxPlanLength = (int)Count(value, what, int.MaxValue) },
                "branchOverTiedConditions" when value.ValueKind is JsonValueKind.True or JsonValueKind.False =>
                    options with { BranchOverTiedConditions = value.GetBoolean() },
                "branchOverTiedConditions" => throw Malformed($"{what} is not true or false"),
                _ => throw Malformed($"{what}: this port does not have the option"),
            };
        }

        if (options.BranchOverTiedConditions is not null && options.Strategy != PlanningStrategy.Backward)
        {
            throw Malformed(
                $"configuration '{name}', option 'branchOverTiedConditions': only the strategy 'backward' reads it");
        }

        return options;
    }

    private static PlanningStrategy ReadStrategy(string strategy, string what) =>
        new PlanningStrategy[] { PlanningStrategy.Forward, PlanningStrategy.ForwardFast, PlanningStrategy.Backward }
            .FirstOrDefault(known => known.Name == strategy)
        ?? throw Malformed($"{what}: there is no strategy '{strategy}'");

    private static List<Configuration> ReadConfigurations(FixtureFile? file)
    {
        var entries = Record(Json(file), "the file", "configurations");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var found = new List<Configuration>();
        foreach (var item in List(entries["configurations"], "'configurations'"))
        {
            var position = found.Count + 1;
            var entry = Record(item, $"entry {position}", "name", "options");
            var name = String(entry["name"], $"the name of entry {position}");
            if (!IsName(name))
            {
                throw Malformed($"configuration '{name}': the name is not of the form of a name");
            }

            if (!seen.Add(name))
            {
                throw Malformed($"configuration '{name}' is listed twice");
            }

            if (name == Default && position != 1)
            {
                throw Malformed($"configuration '{Default}' is not first");
            }

            var options = Object(entry["options"], $"the options of configuration '{name}'");
            found.Add(new Configuration(name, ReadOptions(name, options)));
        }

        return seen.Contains(Default) ? found : throw Malformed($"there is no configuration '{Default}'");
    }

    /// <summary>The measured goals of a world's text, or what stops it from being a world.</summary>
    private static LoadedWorld LoadWorld(string text)
    {
        var loaded = DocumentLoader.Load(text);
        if (!loaded.IsSuccess)
        {
            throw Malformed($"does not load: {loaded.Error}");
        }

        var pool = new List<string>();
        var variables = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var named in loaded.Value.Goals)
        {
            var name = named.Name ?? throw Malformed("holds an unnamed goal");
            if (named.Goal.Conditions is not [var condition] || !named.Goal.Comparisons.IsEmpty)
            {
                throw Malformed($"pool goal '{name}' does not have exactly one condition");
            }

            foreach (var variable in condition.Arguments.OfType<Variable>())
            {
                if (variables.TryGetValue(variable.Name, out var earlier) && earlier != name)
                {
                    throw Malformed($"variable '?{variable.Name}' is in the pool goals '{earlier}' and '{name}'");
                }

                variables[variable.Name] = name;
            }

            pool.Add(name);
        }

        if (pool.Count == 0)
        {
            throw Malformed("has no goal");
        }

        return new LoadedWorld(
            [.. Combinations(pool.Count)
                .Select(positions => positions.Select(position => pool[position]).ToImmutableArray())],
            loaded.Value.Schemas.Schemas.Any(schema =>
                !schema.Comparisons.IsEmpty || schema.AddList.Any(effect => effect is ComputedFact)));
    }

    /// <summary>What a run needs of a world's text: its measured goals, and whether it uses numbers.</summary>
    private sealed record LoadedWorld(List<ImmutableArray<string>> Goals, bool UsesNumbers);

    private static void ReadWorldField(Dictionary<string, JsonElement> entries, string world)
    {
        var recorded = String(entries["world"], "'world'");
        if (recorded != world)
        {
            throw Malformed($"'world' is '{recorded}', which is not the file's own name '{world}'");
        }
    }

    private static ReferenceGoal ReadReferenceGoal(JsonElement value, int index)
    {
        var what = $"goal {index + 1}";
        var answer = Object(value, what).TryGetValue("answer", out var found)
            ? String(found, $"the answer of {what}")
            : throw Malformed($"{what} has no property 'answer'");
        if (answer == "solvable")
        {
            var solvable = Record(value, what, "goal", "answer", "leastCost");
            return new ReferenceGoal(
                GoalNames(solvable["goal"], what),
                Answer.Solvable,
                Count(solvable["leastCost"], $"'leastCost' of {what}"));
        }

        var kind = answer switch
        {
            "impossible" => Answer.Impossible,
            "holdsAtStart" => Answer.HoldsAtStart,
            _ => throw Malformed($"{what} answers '{answer}'"),
        };
        var entry = Record(value, what, "goal", "answer");
        return new ReferenceGoal(GoalNames(entry["goal"], what), kind);
    }

    private static List<ReferenceGoal> ReadReference(
        FixtureFile? file, string world, List<ImmutableArray<string>>? measured)
    {
        var entries = Record(Json(file), "the file", "world", "reachableStates", "goals");
        ReadWorldField(entries, world);
        Count(entries["reachableStates"], "'reachableStates'");
        var goals = List(entries["goals"], "'goals'").Select(ReadReferenceGoal).ToList();
        if (measured is not null
            && !goals.Select(entry => GoalText(entry.Goal)).SequenceEqual(measured.Select(GoalText), StringComparer.Ordinal))
        {
            throw Malformed("does not hold one answer for each measured goal of its world, in goal order");
        }

        return goals;
    }

    private static ImmutableDictionary<string, ImmutableArray<ImmutableArray<string>>> ReadBaseline(
        FixtureFile? file,
        string world,
        IReadOnlyList<Configuration> configurations,
        IReadOnlyList<ReferenceGoal> goals)
    {
        var entries = Record(Json(file), "the file", "world", "solved");
        ReadWorldField(entries, world);
        var solved = Object(entries["solved"], "'solved'");
        var recorded = configurations.Select(configuration => configuration.Name).ToList();
        foreach (var name in recorded.Where(name => !solved.ContainsKey(name)))
        {
            throw Malformed($"world '{world}' has no entry for configuration '{name}'");
        }

        var measured = goals.Select(entry => GoalText(entry.Goal)).ToHashSet(StringComparer.Ordinal);
        var found = ImmutableDictionary.CreateBuilder<string, ImmutableArray<ImmutableArray<string>>>(StringComparer.Ordinal);
        foreach (var (name, value) in solved)
        {
            if (!recorded.Contains(name))
            {
                throw Malformed(
                    $"world '{world}' has an entry for configuration '{name}', which is not in configurations.json");
            }

            var listed = new HashSet<string>(StringComparer.Ordinal);
            var baseline = ImmutableArray.CreateBuilder<ImmutableArray<string>>();
            foreach (var item in List(value, $"'solved.{name}'"))
            {
                var goal = GoalNames(item, $"a goal of 'solved.{name}'");
                var key = GoalText(goal);
                if (!measured.Contains(key))
                {
                    throw Malformed($"'solved.{name}' holds {key}, which is not a measured goal");
                }

                if (!listed.Add(key))
                {
                    throw Malformed($"'solved.{name}' holds {key} twice");
                }

                baseline.Add(goal);
            }

            found.Add(name, baseline.ToImmutable());
        }

        return found.ToImmutable();
    }
}