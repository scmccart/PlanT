using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

using Planter.Planning;

using Xunit;

using static Planter.Tests.Language.SolveRate.Support;

namespace Planter.Tests.Language.SolveRate;

/// <summary>
/// Whole runs on scratch copies of the fixture held in memory, planned in this process: the summary
/// is written whatever fails, it does not depend on the order calls complete in, and two
/// configurations are measured apart.
/// </summary>
public class RunTests
{
    private const string BaselinePath = "borrow-and-return/smith.plain.baseline.json";

    private static readonly Execute InProcess = tasks =>
        Task.FromResult(tasks.Select(Planning.Plan).ToImmutableArray());

    private static async Task<(ImmutableArray<string> Failures, string? Summary)> Measure(
        FixtureSnapshot snapshot, Execute? execute = null)
    {
        var sink = new MemorySink();
        var failures = await Run.Measure(snapshot, execute ?? InProcess, sink);
        return (failures, sink.Text);
    }

    [Fact]
    public async Task ASoundFixture_Passes_AndTwoRunsGiveEqualSummaries()
    {
        var snapshot = Scratch("smith.plain", "lumberjack.plain");

        var first = await Measure(snapshot);
        var second = await Measure(snapshot, Shell.PlanOnThreads);

        Assert.Empty(first.Failures);
        Assert.Empty(second.Failures);
        Assert.Equal(first.Summary, second.Summary);
        using var summary = JsonDocument.Parse(first.Summary!);
        var totals = summary.RootElement.GetProperty("configurations")[0].GetProperty("totals");
        Assert.True(totals.GetProperty("nodesCreated").GetInt64() > 0, "node counts are in the summary");
    }

    [Fact]
    public async Task ALimitThatCostsAGoalOrAProof_Fails_NamingTheGoal()
    {
        // Made-up calls: the plain model solves its first goal and exhausts the others, and the model
        // with limits settles nothing.
        static Observation Call(PlanningTask task, int position) =>
            task.Text.Contains("\nlimit ", StringComparison.Ordinal) ? Failed(PlanningFailureKind.IterationLimitReached)
            : position == 0 ? Solved(6)
            : Failed(PlanningFailureKind.SearchExhausted);
        Execute costly = tasks => Task.FromResult<ImmutableArray<ImmutableArray<Observation>>>(
            [.. tasks.Select(task => task.Goals.Select((_, position) => Call(task, position)).ToImmutableArray())]);

        var (failures, _) = await Measure(Scratch("keys.plain", "keys.with-limits"), costly);

        var costs = failures
            .Where(failure => failure.Contains("the limits cost", StringComparison.Ordinal))
            .ToList();
        const string At = "movement-with-locks/keys.with-limits, configuration default: the limits cost";
        Assert.Contains($"""{At} ["hasGem"]: the plain model solves it""", costs);
        Assert.Contains($"""{At} ["inHall", "inVault"]: the plain model proves it impossible""", costs);
        // The one goal solved and the 74 impossible ones, under each of three configurations.
        Assert.Equal(3 * 75, costs.Count);
    }

    [Fact]
    public async Task ARefusal_FailsTheRun_OnlyInAWorldWithoutAComparisonOrASum()
    {
        Execute refusing = tasks => Task.FromResult<ImmutableArray<ImmutableArray<Observation>>>(
            [.. tasks.Select(task => task.Goals
                .Select(_ => Failed(PlanningFailureKind.StrategyCannotHandleModel, 0, 0))
                .ToImmutableArray())]);
        async Task<List<string>> Refusals(string world) =>
            [.. (await Measure(Scratch(world), refusing)).Failures
                .Where(failure => failure.Contains("the strategy refuses the world", StringComparison.Ordinal))];

        Assert.Empty(await Refusals("skirmish.plain"));
        // The other model lists its levels as facts, so it gives no strategy a reason to refuse it.
        const string World = "counting-and-thresholds/skirmish.levels-as-facts, configuration";
        const string Refusal = "the strategy refuses the world, which holds neither a comparison nor a sum";
        Assert.Equal(
            [$"{World} default: {Refusal}", $"{World} forward-fast: {Refusal}", $"{World} backward: {Refusal}"],
            await Refusals("skirmish.levels-as-facts"));
    }

    [Fact]
    public async Task Backward_RefusesTheSkirmish_AndNoOtherStrategyDoes()
    {
        var (failures, written) = await Measure(Scratch("skirmish.plain"));

        Assert.Empty(failures);
        using var summary = JsonDocument.Parse(written!);
        Assert.Equal(
            [("default", false, 41), ("forward-fast", false, 41), ("backward", true, 0)],
            summary.RootElement.GetProperty("configurations").EnumerateArray().Select(c => (
                c.GetProperty("configuration").GetString()!,
                c.GetProperty("worlds")[0].GetProperty("refused").GetBoolean(),
                c.GetProperty("totals").GetProperty("measured").GetInt32())));
    }

    [Fact]
    public async Task TheSummary_DoesNotDependOnCompletionOrder()
    {
        var snapshot = Scratch("smith.plain", "lumberjack.plain", "tactics-m.plain");
        var completed = new List<int>();

        // Every task is in flight at once, and each finishes only after the one that started after it.
        Execute backwards = tasks =>
        {
            var gates = tasks
                .Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))
                .ToArray();
            gates[^1].SetResult();
            return Run.InLanes([.. Enumerable.Range(0, tasks.Length)], tasks.Length, async position =>
            {
                await gates[position].Task;
                var calls = Planning.Plan(tasks[position]);
                completed.Add(position);
                if (position > 0)
                {
                    gates[position - 1].SetResult();
                }

                return calls;
            });
        };

        var forwards = await Measure(snapshot);
        var reversed = await Measure(snapshot, backwards);

        Assert.Empty(forwards.Failures);
        Assert.Empty(reversed.Failures);
        // Three worlds under each of the three recorded configurations.
        Assert.Equal(Enumerable.Range(0, 9).Reverse(), completed);
        Assert.Equal(forwards.Summary, reversed.Summary);
    }

    [Fact]
    public async Task Lanes_AreLimited_AndResultsKeepTheOrderOfTheItems()
    {
        var running = 0;
        var most = 0;
        // The first item waits for a second to start, so two lanes overlap however slow the machine
        // is. The time limit only turns a runner with one lane into a failure rather than a hang.
        var together = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var results = await Run.InLanes([30, 10, 20, 0, 5], 2, async turns =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref most, now);
            if (now == 2)
            {
                together.TrySetResult();
            }

            await together.Task.WaitAsync(TimeSpan.FromSeconds(120));
            for (var turn = 0; turn <= turns; turn++)
            {
                await Task.Yield();
            }

            Interlocked.Decrement(ref running);
            return turns;
        });

        Assert.Equal([30, 10, 20, 0, 5], results);
        Assert.Equal(2, most);
        Assert.Empty(await Run.InLanes(ImmutableArray<int>.Empty, 4, Task.FromResult));
    }

    private static void InterlockedMax(ref int most, int value)
    {
        for (var seen = Volatile.Read(ref most); value > seen; seen = Volatile.Read(ref most))
        {
            Interlocked.CompareExchange(ref most, value, seen);
        }
    }

    [Fact]
    public void TheTasksExpectedToRunLongest_ArePlannedFirst()
    {
        var all = Sound(Scratch("smith.plain", "lumberjack.plain"));
        var measurement = all with { Configurations = [.. all.Configurations.Where(c => c.Name == "backward")] };

        // Under `backward`, smith leaves 78 planned goals out of its baseline and lumberjack 82.
        Assert.Equal(
            ["lumberjack.plain", "smith.plain"],
            Run.Schedule(measurement).Select(task => measurement.Worlds[task.World].World));
    }

    [Theory]
    [InlineData("a gained goal", """^borrow-and-return/smith\.plain, configuration default: gained \[""")]
    [InlineData("no baseline", @"smith\.plain\.baseline\.json: is missing")]
    [InlineData("a baseline that does not parse", @"smith\.plain\.baseline\.json: malformed JSON")]
    public async Task AFailingRun_StillWritesItsSummary(string fault, string expected)
    {
        var snapshot = Scratch("smith.plain");
        var recorded = Support.Read(snapshot, BaselinePath);
        var baseline = fault switch
        {
            "a gained goal" => new Regex("\n {4}\\[[^\n]*\\],").Replace(recorded, "", 1),
            "no baseline" => null,
            _ => "{",
        };
        var passing = await Measure(snapshot);
        Assert.Empty(passing.Failures);

        var failing = await Measure(Edit(snapshot, BaselinePath, baseline));

        Assert.Matches(expected, Assert.Single(failing.Failures));
        Assert.Equal(passing.Summary, failing.Summary);
    }

    /// <summary>
    /// Plans in this process, then changes what <c>default</c> saw of the first goal that
    /// <paramref name="of"/> picks.
    /// </summary>
    private static Execute Doctored(Func<Observation, bool> of, Func<Observation, Observation> change) => tasks =>
    {
        var done = false;
        return Task.FromResult(tasks.Select(task =>
        {
            var calls = Planning.Plan(task);
            var at = calls.ToList().FindIndex(call => of(call));
            if (done || task.Options != new ConfigurationOptions() || at < 0)
            {
                return calls;
            }

            done = true;
            return calls.SetItem(at, change(calls[at]));
        }).ToImmutableArray());
    };

    [Fact]
    public async Task ADearerPlanUnderDefault_FailsTheRun()
    {
        var dearer = Doctored(
            call => call is Solved, call => (Solved)call with { Cost = ((Solved)call).Cost + 100 });

        var (failures, summary) = await Measure(Scratch("smith.plain"), dearer);

        Assert.Matches(
            @"^borrow-and-return/smith\.plain, configuration default: plan for \[.*above the least cost",
            Assert.Single(failures));
        Assert.NotNull(summary);
    }

    [Fact]
    public async Task AFalselyExhaustedGoal_FailsTheRun()
    {
        var exhausted = Doctored(
            call => call is Solved,
            call => new Failed(PlanningFailureKind.SearchExhausted, call.NodesExpanded, call.NodesCreated));

        var (failures, _) = await Measure(Scratch("smith.plain"), exhausted);

        const string At = @"^borrow-and-return/smith\.plain, configuration default: ";
        Assert.Collection(
            failures,
            broken => Assert.StartsWith("configuration default solves ", broken, StringComparison.Ordinal),
            lost => Assert.Matches(At + @"lost \[.*SearchExhausted", lost),
            proof => Assert.Matches(At + @"the solvable goal \[.* is reported as exhausted", proof));
    }

    [Fact]
    public async Task AFixtureThatCannotBeMeasured_LeavesNoSummary()
    {
        var sink = new MemorySink();
        sink.Write("from an earlier run");

        var failures = await Run.Measure(Edit(Scratch("smith.plain"), "bounds.json", "{}"), InProcess, sink);

        Assert.StartsWith("bounds.json: ", failures[0], StringComparison.Ordinal);
        Assert.Null(sink.Text);
    }

    [Fact]
    public async Task TwoConfigurations_AreMeasuredAndPinnedApart()
    {
        var two = Edit(
            Scratch("smith.plain", "kitchen.plain"),
            "configurations.json",
            """
            { "configurations": [
              { "name": "default", "options": {} },
              { "name": "branch-over-ties", "options": { "strategy": "backward", "branchOverTiedConditions": true } }
            ] }
            """);

        // Each distinct task is planned once: the runs below repeat their calls.
        var planned = new Dictionary<string, ImmutableArray<Observation>>(StringComparer.Ordinal);
        ImmutableArray<Observation> PlanOnce(PlanningTask task)
        {
            var key = $"{task.Options}{string.Concat(task.Goals.Select(Fixture.GoalText))}{task.Text}";
            return planned.TryGetValue(key, out var calls) ? calls : planned[key] = Planning.Plan(task);
        }

        Execute remembered = tasks => Task.FromResult(tasks.Select(PlanOnce).ToImmutableArray());

        // The goals each of the two configurations solves, by world, found by planning them.
        var measurement = Fixture.Read(two).Measurement;
        Assert.NotNull(measurement);
        var sets = measurement.Worlds.ToDictionary(
            world => $"{world.Type}/{world.World}",
            world =>
            {
                ImmutableArray<ImmutableArray<string>> goals =
                    [.. world.Goals.Where(entry => entry.Answer != Answer.HoldsAtStart).Select(entry => entry.Goal)];
                return measurement.Configurations.Select(configuration =>
                {
                    var calls = PlanOnce(new PlanningTask(world.Text, goals, measurement.Bounds, configuration.Options));
                    return goals.Where((_, index) => calls[index] is Solved).ToList();
                }).ToList();
            },
            StringComparer.Ordinal);

        string BaselineText(string world, IEnumerable<ImmutableArray<string>> first, IEnumerable<ImmutableArray<string>> second) =>
            JsonSerializer.Serialize(new
            {
                world,
                solved = new Dictionary<string, IEnumerable<ImmutableArray<string>>>(StringComparer.Ordinal)
                {
                    ["default"] = first,
                    ["branch-over-ties"] = second,
                },
            });

        var snapshot = sets.Aggregate(
            two,
            (current, set) => Edit(
                current,
                $"{set.Key}.baseline.json",
                BaselineText(set.Key.Split('/')[1], set.Value[0], set.Value[1])));

        var smith = sets["borrow-and-return/smith.plain"];
        var ties = smith[1].Select(Fixture.GoalText).ToHashSet(StringComparer.Ordinal);
        var defaultOnly = smith[0].First(goal => !ties.Contains(Fixture.GoalText(goal)));

        var (failures, text) = await Measure(snapshot, remembered);
        Assert.Empty(failures);
        using var document = JsonDocument.Parse(text!);
        var sections = document.RootElement.GetProperty("configurations").EnumerateArray().ToList();

        // The summary has a section for each configuration.
        Assert.Equal(
            ["default {}", "branch-over-ties {\"strategy\":\"backward\",\"branchOverTiedConditions\":true}"],
            sections.Select(section =>
                $"{section.GetProperty("configuration").GetString()} {JsonSerializer.Serialize(section.GetProperty("options"))}"));
        for (var c = 0; c < sections.Count; c++)
        {
            foreach (var world in sections[c].GetProperty("worlds").EnumerateArray())
            {
                var path = $"{world.GetProperty("type").GetString()}/{world.GetProperty("world").GetString()}";
                Assert.Equal(sets[path][c].Count, world.GetProperty("solved").GetInt32());
            }
        }

        // Comparisons cover each type and the totals, over the goals both solved.
        int Both(string path)
        {
            var keys = sets[path][1].Select(Fixture.GoalText).ToHashSet(StringComparer.Ordinal);
            return sets[path][0].Count(goal => keys.Contains(Fixture.GoalText(goal)));
        }

        var smithBoth = Both("borrow-and-return/smith.plain");
        var kitchenBoth = Both("restore-and-toggle/kitchen.plain");
        var comparisons = document.RootElement.GetProperty("comparisons").EnumerateArray().ToList();
        Assert.Equal(
            [("borrow-and-return", smithBoth), ("restore-and-toggle", kitchenBoth), (null, smithBoth + kitchenBoth)],
            comparisons.Select(c => (c.GetProperty("type").GetString(), c.GetProperty("solvedByEvery").GetInt32())));
        Assert.InRange(smithBoth, 1, smith[0].Count - 1);

        // Over fewer goals than a configuration solved, the sum is below its whole-world count.
        var counted = comparisons[0].GetProperty("configurations");
        for (var c = 0; c < sections.Count; c++)
        {
            var whole = sections[c].GetProperty("types")[0].GetProperty("nodesExpanded").GetInt64();
            Assert.InRange(counted[c].GetProperty("nodesExpanded").GetInt64(), 1, whole - 1);
        }

        // Moved to the other configuration's baseline, a goal is gained by one and lost by the other.
        var moved = Edit(snapshot, BaselinePath, BaselineText(
            "smith.plain",
            smith[0].Where(goal => Fixture.GoalText(goal) != Fixture.GoalText(defaultOnly)),
            smith[1].Append(defaultOnly)));
        var found = (await Measure(moved, remembered)).Failures;

        const string At = "borrow-and-return/smith.plain, configuration";
        Assert.Equal(2, found.Length);
        Assert.Equal($"{At} default: gained {Fixture.GoalText(defaultOnly)}", found[0]);
        Assert.StartsWith(
            $"{At} branch-over-ties: lost {Fixture.GoalText(defaultOnly)}: ", found[1], StringComparison.Ordinal);
    }
}