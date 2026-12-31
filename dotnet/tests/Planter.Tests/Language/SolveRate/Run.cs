using System.Collections.Immutable;
using System.Linq;

namespace Planter.Tests.Language.SolveRate;

/// <summary>Plans every task and gives the observations of each, in the tasks' order.</summary>
internal delegate Task<ImmutableArray<ImmutableArray<Observation>>> Execute(ImmutableArray<PlanningTask> tasks);

/// <summary>Where the summary goes. <see cref="Clear"/> removes what an earlier run left.</summary>
internal interface ISummarySink
{
    void Clear();

    void Write(string text);
}

/// <summary>One world under one configuration: the task, and where its observations belong.</summary>
internal sealed record ScheduledTask(int Configuration, int World, PlanningTask Task);

/// <summary>
/// One run of the measurement: read, plan, summarise, write, and only then report. The two effects,
/// planning and writing the summary, are passed in.
/// </summary>
internal static class Run
{
    /// <summary>
    /// Runs <paramref name="run"/> for each of <paramref name="items"/>, at most
    /// <paramref name="lanes"/> at a time, starting them in order. The results are in the order of the
    /// items, however the runs complete.
    /// </summary>
    public static async Task<ImmutableArray<TResult>> InLanes<T, TResult>(
        ImmutableArray<T> items, int lanes, Func<T, Task<TResult>> run)
    {
        var results = new TResult[items.Length];
        var next = 0;

        async Task Lane()
        {
            for (var index = Interlocked.Increment(ref next) - 1;
                index < items.Length;
                index = Interlocked.Increment(ref next) - 1)
            {
                results[index] = await run(items[index]);
            }
        }

        await Task.WhenAll(Enumerable.Range(0, Math.Min(Math.Max(lanes, 1), items.Length)).Select(_ => Lane()));
        return [.. results];
    }

    /// <summary>
    /// The tasks of a measurement, the ones expected to run longest first. A call that solves its
    /// goal is cheap and one that fails often runs to a bound, so the guess is the number of goals the
    /// baseline does not list. The order changes only how long a run takes.
    /// </summary>
    public static ImmutableArray<ScheduledTask> Schedule(Measurement measurement) =>
        [.. measurement.Configurations
            .SelectMany((configuration, c) => measurement.Worlds.Select((world, w) =>
            {
                ImmutableArray<ImmutableArray<string>> goals = [.. world.Goals
                    .Where(entry => entry.Answer != Answer.HoldsAtStart)
                    .Select(entry => entry.Goal)];
                var listed = world.Baseline?[configuration.Name].Length ?? 0;
                var task = new PlanningTask(world.Text, goals, measurement.Bounds, configuration.Options);
                return (Scheduled: new ScheduledTask(c, w, task), Expected: goals.Length - listed);
            }))
            // The sort is stable, so ties keep the recorded order.
            .OrderByDescending(entry => entry.Expected)
            .Select(entry => entry.Scheduled)];

    /// <summary>
    /// Measures <paramref name="snapshot"/> and returns every reason the run fails; an empty list is a
    /// pass. The summary is written before the failures are returned. No summary is left when the
    /// fixture cannot be measured.
    /// </summary>
    public static async Task<ImmutableArray<string>> Measure(
        FixtureSnapshot snapshot, Execute execute, ISummarySink sink)
    {
        sink.Clear();
        var (measurement, faults) = Fixture.Read(snapshot);
        if (measurement is null)
        {
            return faults;
        }

        var tasks = Schedule(measurement);
        var results = await execute([.. tasks.Select(scheduled => scheduled.Task)]);
        var observed = measurement.Configurations
            .Select(_ => new ImmutableArray<Observation?>[measurement.Worlds.Length])
            .ToList();
        foreach (var (scheduled, calls) in tasks.Zip(results))
        {
            // Spread the observations back over every measured goal, leaving the unplanned ones empty.
            var next = 0;
            observed[scheduled.Configuration][scheduled.World] = [.. measurement.Worlds[scheduled.World].Goals
                .Select(entry => entry.Answer == Answer.HoldsAtStart ? null : calls[next++])];
        }

        var summary = Summaries.Of(measurement, [.. observed.Select(worlds => worlds.ToImmutableArray())]);
        sink.Write(Summaries.Serialize(summary));

        var failures = faults.ToBuilder();
        if (Summaries.BrokenAcceptance(summary) is string broken)
        {
            failures.Add(broken);
        }

        foreach (var (configuration, worlds) in measurement.Configurations.Zip(observed))
        {
            var promised = Planning.GuaranteesOf(configuration.Options);
            foreach (var (world, outcomes) in measurement.Worlds.Zip(worlds))
            {
                var found = Comparison.Failures(
                    promised, world.Goals, world.Baseline?[configuration.Name], outcomes);
                if (Comparison.IsRefused(outcomes) && !world.UsesNumbers)
                {
                    found = found.Add(Comparison.RefusedWithoutNumbers);
                }

                if (world.Model == "with-limits")
                {
                    found = found.AddRange(measurement.Worlds.Zip(worlds)
                        .Where(other => other.First.Type == world.Type
                            && other.First.Problem == world.Problem
                            && other.First.Model == "plain")
                        .SelectMany(plain => Comparison.LimitCosts(
                            (plain.First.Goals, plain.Second), (world.Goals, outcomes))));
                }

                failures.AddRange(found
                    .Select(failure => $"{world.Type}/{world.World}, configuration {configuration.Name}: {failure}"));
            }
        }

        return failures.ToImmutable();
    }
}