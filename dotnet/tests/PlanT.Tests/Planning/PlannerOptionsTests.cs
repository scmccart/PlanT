using PlanT.Planning;

using Xunit;

namespace PlanT.Tests.Planning;

public class PlannerOptionsTests
{
    [Fact]
    public void Defaults_MatchDocumentedPosture()
    {
        var options = new PlannerOptions();

        Assert.Equal(20_000, options.MaxIterations);
        Assert.Null(options.Timeout);
        Assert.Null(options.MaxPlanLength);
        Assert.Equal<PlanningHeuristic>(Heuristics.UnsatisfiedConditionCount, options.Heuristic);
        Assert.Null(options.CandidateOrdering);
        Assert.Same(TimeProvider.System, options.TimeProvider);
        Assert.Null(options.Observer);
    }

    [Fact]
    public void WithExpression_OverridesOnlyNamedMembers()
    {
        var options = new PlannerOptions { MaxIterations = 50 };

        var withTimeout = options with { Timeout = TimeSpan.FromSeconds(1) };

        Assert.Equal(50, withTimeout.MaxIterations);
        Assert.Equal(TimeSpan.FromSeconds(1), withTimeout.Timeout);
    }
}