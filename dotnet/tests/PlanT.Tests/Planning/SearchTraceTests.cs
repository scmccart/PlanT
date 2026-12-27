using System.Linq;
using System.Text.Json;

using PlanT.Planning;
using PlanT.ScenarioTests;

using Xunit;

namespace PlanT.Tests.Planning;

/// <summary>
/// The shared search-trace fixtures, one test per file under the root <c>fixtures/search-trace/</c>,
/// and the checks that the runner itself rejects what it must. A case that fails here is a
/// difference from docs/designs/planner.md's "Search Observation", never a reason to edit the case.
/// </summary>
public class SearchTraceTests
{
    /// <summary>Every case's file name, once for each of the two runs.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();
            foreach (var name in SearchTraceRunner.Discover(SearchTraceRunner.Root))
            {
                foreach (var run in SearchTraceRun.All)
                {
                    cases.Add(name, run.Label);
                }
            }

            return cases;
        }
    }

    /// <summary>
    /// <c>fixtures/search-trace/README.md</c> step 3: every case is planned under the canonical
    /// order and with no candidate ordering, and each run must give the recorded events.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public void Case_MatchesTheSearch(string name, string run)
    {
        var traceRun = SearchTraceRun.All.Single(candidate => candidate.Label == run);

        var mismatch = SearchTraceRunner.Check(SearchTraceRunner.Parse(name, ReadCase(name)), traceRun);

        Assert.True(mismatch is null, mismatch);
    }

    [Fact]
    public void Runs_AreTheCanonicalOrderAndNoOrdering()
    {
        Assert.Equal(["canonical order, ascending", "no candidate ordering"], SearchTraceRun.All.Select(static run => run.Label));
        Assert.Same(CanonicalFactComparer.Ascending, SearchTraceRun.CanonicalAscending.CandidateOrdering);
        Assert.Null(SearchTraceRun.NoOrdering.CandidateOrdering);
    }

    /// <summary>
    /// The eight facts are listed in descending canonical order and the recorded events create them
    /// ascending, so the run with no ordering shows the planner's own order, not the fact list's or
    /// a hash set's.
    /// </summary>
    [Fact]
    public void EightMatchingFacts_AreTriedInCanonicalOrderWithNoOrdering()
    {
        const string Name = "resolve-many-candidates.json";

        var events = SearchTraceRunner.Observe(SearchTraceRunner.Parse(Name, ReadCase(Name)), SearchTraceRun.NoOrdering);

        var tried = events.OfType<NodeCreated>()
            .Select(static created => created.Move)
            .OfType<Resolved>()
            .Select(static move => move.Fact.ToString());
        Assert.Equal(
            ["has(B)", "has(a)", "has(aa)", "has(-3)", "has(2)", "has(10)", "has(1.5)", "has(true)"],
            tried);
    }

    /// <summary>
    /// The required vocabulary is read from the assembly, so adding a kind without a case for it
    /// fails here. <see cref="Case_MatchesTheSearch"/> proves the observed events are the fixtures'.
    /// </summary>
    [Fact]
    public void Cases_CoverEveryEventKindMoveCandidateAndReason()
    {
        var events = SearchTraceRunner.Discover(SearchTraceRunner.Root)
            .SelectMany(name => SearchTraceRunner.Observe(
                SearchTraceRunner.Parse(name, ReadCase(name)), SearchTraceRun.CanonicalAscending))
            .ToArray();
        var moves = events.OfType<NodeCreated>().Select(static created => created.Move).OfType<SearchMove>().ToArray();
        var rejections = events.OfType<CandidateRejected>().ToArray();
        var seen = events.Cast<object>()
            .Concat(moves)
            .Concat(rejections.Select(static rejected => rejected.Candidate))
            .Concat(rejections.Select(static rejected => rejected.Reason))
            .Select(static value => value.GetType())
            .ToHashSet();

        Type[] unions = [typeof(SearchEvent), typeof(SearchMove), typeof(SearchCandidate), typeof(RejectionReason)];
        var required = typeof(SearchEvent).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && unions.Any(union => union.IsAssignableFrom(type)))
            .ToArray();

        Assert.Equal(13, required.Length);
        Assert.Empty(required.Where(type => !seen.Contains(type)).Select(static type => type.Name));
        Assert.Contains(moves.OfType<Regressed>(), static move => !move.Supplied.IsEmpty);
    }

    [Theory]
    [InlineData("canonical order, ascending")]
    [InlineData("no candidate ordering")]
    public void AlteredCopy_FailsNamingTheCaseTheRunAndTheEvent(string run)
    {
        var traceRun = SearchTraceRun.All.Single(candidate => candidate.Label == run);
        var original = ReadCase("firewood-basic.json");
        var altered = original.Replace("\"fact\":\"mature(oak3)\"", "\"fact\":\"mature(elm1)\"", StringComparison.Ordinal);
        Assert.NotEqual(original, altered);

        var mismatch = SearchTraceRunner.Check(SearchTraceRunner.Parse("altered.json", altered), traceRun);

        Assert.NotNull(mismatch);
        Assert.StartsWith($"altered.json ({run}): event 16 differs: expected {{", mismatch, StringComparison.Ordinal);
        var sides = mismatch.Split(", got ");
        Assert.Equal(2, sides.Length);
        Assert.Contains("mature(elm1)", sides[0], StringComparison.Ordinal);
        Assert.Contains("mature(oak3)", sides[1], StringComparison.Ordinal);
    }

    /// <summary>
    /// Scenario "Counts agree on a plan": <c>fixtures/search-trace/README.md</c> step 5 compares the
    /// node-creation events of each run with the outcome's nodes created. Every case passes
    /// <see cref="Case_MatchesTheSearch"/> only if they agree, and this names the numbers.
    /// </summary>
    [Fact]
    public void EveryCase_CountsAsManyNodeCreationEventsAsItsOutcomeReportsNodesCreated()
    {
        foreach (var name in SearchTraceRunner.Discover(SearchTraceRunner.Root))
        {
            foreach (var run in SearchTraceRun.All)
            {
                var (events, nodesCreated) = SearchTraceRunner.ObserveWithCount(
                    SearchTraceRunner.Parse(name, ReadCase(name)), run);

                Assert.True(
                    events.OfType<NodeCreated>().Count() == nodesCreated,
                    $"{name} ({run.Label}): {events.OfType<NodeCreated>().Count()} node-creation events, nodesCreated {nodesCreated}");
            }
        }
    }

    [Fact]
    public void CountMismatch_NamesTheCaseTheRunAndBothNumbers()
    {
        Assert.Null(SearchTraceRunner.CountMismatch("case.json (a run)", 7, 7));
        Assert.Equal(
            "case.json (no candidate ordering): 7 node-creation events but nodesCreated is 8",
            SearchTraceRunner.CountMismatch("case.json (no candidate ordering)", 7, 8));
        Assert.Equal(
            "case.json (a run): 8 node-creation events but nodesCreated is 7",
            SearchTraceRunner.CountMismatch("case.json (a run)", 8, 7));
        Assert.Equal(
            "case.json (a run): 0 node-creation events but nodesCreated is 1",
            SearchTraceRunner.CountMismatch("case.json (a run)", 0, 1));
    }

    /// <summary>
    /// A case's own <c>maxNodesCreated</c> reaches the planner (the events stop after twelve), and
    /// the counts still agree at the limit, so the only difference the check finds is in the events.
    /// </summary>
    [Theory]
    [InlineData("canonical order, ascending")]
    [InlineData("no candidate ordering")]
    public void Options_MaxNodesCreated_OverridesTheScenariosLimit_AndTheCountsAgreeAtTheLimit(string run)
    {
        const string Scenario = "\"scenario\": \"firewood-basic\",";
        var traceRun = SearchTraceRun.All.Single(candidate => candidate.Label == run);
        var original = ReadCase("firewood-basic.json");
        var altered = original.Replace(Scenario, Scenario + "\"options\":{\"maxNodesCreated\":4},", StringComparison.Ordinal);
        Assert.NotEqual(original, altered);
        var traceCase = SearchTraceRunner.Parse("altered.json", altered);

        var (events, nodesCreated) = SearchTraceRunner.ObserveWithCount(traceCase, traceRun);
        var mismatch = SearchTraceRunner.Check(traceCase, traceRun);

        Assert.Equal(4, nodesCreated);
        Assert.Equal(4, events.OfType<NodeCreated>().Count());
        Assert.Equal(12, events.Count);
        Assert.StartsWith($"altered.json ({run}): event 12 differs: expected {{", mismatch, StringComparison.Ordinal);
        Assert.EndsWith("got no event", mismatch, StringComparison.Ordinal);
    }

    [Fact]
    public void Options_NegativeMaxNodesCreated_FailsLoudly()
    {
        const string Scenario = "\"scenario\": \"firewood-basic\",";
        var altered = ReadCase("firewood-basic.json")
            .Replace(Scenario, Scenario + "\"options\":{\"maxNodesCreated\":-4},", StringComparison.Ordinal);

        var error = Assert.Throws<ScenarioLoadException>(
            () => SearchTraceRunner.Check(SearchTraceRunner.Parse("altered.json", altered)));

        Assert.Contains("options.maxNodesCreated", error.Message, StringComparison.Ordinal);
        Assert.Contains("non-negative", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[0,1,1]", "[0,2,2]", """{"expanded":1}""", """{"expanded":2}""")]
    [InlineData("[0,1]", "[0]", """{"expanded":1}""", "no event")]
    [InlineData("[0]", "[0,1]", "no event", """{"expanded":1}""")]
    public void Mismatch_NamesTheFirstDifferingEvent(string expected, string actual, string expectedEvent, string actualEvent)
    {
        static JsonElement[] Expansions(string nodes) =>
            [.. JsonSerializer.Deserialize<int[]>(nodes)!.Select(static node => Json($$"""{"expanded":{{node}}}"""))];

        Assert.Equal(
            $"case.json: event 1 differs: expected {expectedEvent}, got {actualEvent}",
            SearchTraceRunner.Mismatch("case.json", Expansions(expected), Expansions(actual)));
    }

    [Theory]
    [InlineData("""{"created":0,"open":["a","b"],"g":1.0}""", true)]
    [InlineData("""{"created":0,"open":["b","a"],"g":1}""", false)]
    [InlineData("""{"created":0,"open":["a","b"],"g":1.5}""", false)]
    [InlineData("""{"created":0,"open":["a","b"]}""", false)]
    [InlineData("""{"created":0,"open":["a","b"],"g":1,"extra":true}""", false)]
    public void Comparison_IsExactExceptThatNumbersCompareByValue(string actual, bool matches)
    {
        var expected = Json("""{"created":0,"open":["a","b"],"g":1}""");

        Assert.Equal(matches, SearchTraceRunner.Mismatch("case.json", [expected], [Json(actual)]) is null);
    }

    [Theory]
    [InlineData("""{"scenario":"a","description":"b","events":[],"note":1}""", "note")]
    [InlineData("""{"scenario":"a","description":"b","options":{"depth":1},"events":[]}""", "depth")]
    [InlineData("""{"description":"b","events":[]}""", "'scenario' is required")]
    [InlineData("""{"scenario":"a","events":[]}""", "'description' is required")]
    [InlineData("""{"scenario":"a","description":"b"}""", "'events' is required")]
    public void MalformedCase_IsRejected(string json, string problem)
    {
        var error = Assert.Throws<SearchTraceFormatException>(() => SearchTraceRunner.Parse("bad.json", json));

        Assert.StartsWith("bad.json: ", error.Message, StringComparison.Ordinal);
        Assert.Contains(problem, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownFieldInAnEvent_FailsTheCase()
    {
        var altered = ReadCase("unsolvable-goal.json").Replace("{\"expanded\":0}", "{\"expanded\":0,\"note\":1}", StringComparison.Ordinal);

        var mismatch = SearchTraceRunner.Check(SearchTraceRunner.Parse("altered.json", altered));

        Assert.StartsWith("altered.json (canonical order, ascending): event 1 differs", mismatch, StringComparison.Ordinal);
    }

    [Fact]
    public void DirectoryWithoutCases_Fails()
    {
        var directory = Directory.CreateTempSubdirectory("plant-search-trace-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "README.md"), "not a case");

            var error = Assert.Throws<SearchTraceFormatException>(() => SearchTraceRunner.Discover(directory.FullName));
            Assert.Contains("no search-trace cases", error.Message, StringComparison.Ordinal);
            Assert.Throws<SearchTraceFormatException>(
                () => SearchTraceRunner.Discover(Path.Combine(directory.FullName, "missing")));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void UnknownScenario_Fails()
    {
        var traceCase = SearchTraceRunner.Parse("case.json", """{"scenario":"nonesuch","description":"b","events":[]}""");

        var error = Assert.Throws<SearchTraceFormatException>(() => SearchTraceRunner.Check(traceCase));

        Assert.Contains("0 corpus scenarios named 'nonesuch'", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The scenario's own plan-length limit must survive an override of something else.</summary>
    [Fact]
    public void Options_OverrideOnlyTheFieldsTheyName()
    {
        const string Scenario = "\"scenario\": \"length-cap-exhaustion\",";
        var original = ReadCase("length-cap-exhaustion.json");
        var altered = original.Replace(Scenario, Scenario + "\"options\":{\"maxIterations\":1000},", StringComparison.Ordinal);
        Assert.NotEqual(original, altered);

        Assert.Null(SearchTraceRunner.Check(SearchTraceRunner.Parse("altered.json", altered)));
    }

    private static string ReadCase(string name) => File.ReadAllText(Path.Combine(SearchTraceRunner.Root, name));

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);
}