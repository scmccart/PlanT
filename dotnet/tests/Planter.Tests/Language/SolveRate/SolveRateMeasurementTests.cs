using Xunit;

namespace Planter.Tests.Language.SolveRate;

/// <summary>
/// The solve-rate measurement (ADR-0018): plans every measured goal of <c>fixtures/solve-rate/</c>,
/// writes the summary, and compares what was solved with the recorded baselines.
/// </summary>
public class SolveRateMeasurementTests
{
    [Fact]
    public async Task EveryWorld_SolvesTheGoalsItsBaselineLists()
    {
        var failures = await Run.Measure(
            Shell.ReadSnapshot(Shell.FixtureRoot), Shell.PlanOnThreads, new SummaryFile(Shell.SummaryPath));

        Assert.True(failures.IsEmpty, "the measurement failed:\n" + string.Join("\n", failures));
    }
}