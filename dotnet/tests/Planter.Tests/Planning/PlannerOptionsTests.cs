using Planter.Planning;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.Planning;

public class PlannerOptionsTests
{
    [Fact]
    public void Defaults_MatchDocumentedPosture()
    {
        var options = new PlannerOptions();

        Assert.Same(PlanningStrategy.Forward, options.Strategy);
        Assert.Equal(20_000, options.MaxIterations);
        Assert.Equal(500_000, options.MaxGroundSteps);
        Assert.Null(options.Timeout);
        Assert.Null(options.MaxPlanLength);
        Assert.Same(TimeProvider.System, options.TimeProvider);
        Assert.Null(options.Observer);
    }

    [Fact]
    public void Defaults_OfTheBackwardStrategy_MatchDocumentedPosture()
    {
        var strategy = PlanningStrategy.Backward;

        Assert.Equal<PlanningHeuristic>(Heuristics.UnsatisfiedConditionCount, strategy.Heuristic);
        Assert.Null(strategy.CandidateOrdering);
        Assert.False(strategy.BranchOverTiedConditions);
        Assert.Null(strategy.MaxSelectionRevisits);
    }

    [Fact]
    public void Strategies_HaveTheNamesTheCorpusUses()
    {
        Assert.Equal("forward", PlanningStrategy.Forward.Name);
        Assert.Equal("forwardFast", PlanningStrategy.ForwardFast.Name);
        Assert.Equal("backward", PlanningStrategy.Backward.Name);
    }

    [Fact]
    public void Construction_NullStrategy_Throws()
    {
        Assert.Throws<ArgumentNullException>(static () => new PlannerOptions { Strategy = null! });
    }

    [Fact]
    public void Default_MaxNodesCreated_IsTwoHundredThousand()
    {
        Assert.Equal(200_000, new PlannerOptions().MaxNodesCreated);
    }

    [Fact]
    public void WithExpression_MaxNodesCreated_ReplacesTheDefaultAndNullRemovesTheLimit()
    {
        var options = new PlannerOptions() with { MaxNodesCreated = 243 };
        Assert.Equal(243, options.MaxNodesCreated);

        // A limit of zero is representable: it is a limit, not "unbounded".
        options = options with { MaxNodesCreated = 0 };
        Assert.Equal(0, options.MaxNodesCreated);

        options = options with { MaxNodesCreated = null };
        Assert.Null(options.MaxNodesCreated);
    }

    [Fact]
    public void WithExpression_MaxGroundSteps_ReplacesTheDefaultAndNullRemovesTheLimit()
    {
        var options = new PlannerOptions() with { MaxGroundSteps = 0 };
        Assert.Equal(0, options.MaxGroundSteps);

        options = options with { MaxGroundSteps = null };
        Assert.Null(options.MaxGroundSteps);
    }

    [Fact]
    public void Construction_NegativeMaxGroundSteps_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(static () => new PlannerOptions { MaxGroundSteps = -1 });
    }

    [Fact]
    public void WithExpression_MaxNodesCreated_LeavesTheOtherBoundsAlone()
    {
        var options = new PlannerOptions() with { MaxNodesCreated = 7 };

        Assert.Equal(20_000, options.MaxIterations);
        Assert.Null(options.Timeout);
        Assert.Null(options.MaxPlanLength);
    }

    [Fact]
    public void WithExpression_MaxSelectionRevisits_ReplacesTheDefaultAndNullRemovesTheLimit()
    {
        var strategy = PlanningStrategy.Backward with { MaxSelectionRevisits = 3 };
        Assert.Equal(3, strategy.MaxSelectionRevisits);

        strategy = strategy with { MaxSelectionRevisits = 0 };
        Assert.Equal(0, strategy.MaxSelectionRevisits);

        strategy = strategy with { MaxSelectionRevisits = null };
        Assert.Null(strategy.MaxSelectionRevisits);
    }

    [Fact]
    public void Construction_NegativeMaxSelectionRevisits_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            static () => PlanningStrategy.Backward with { MaxSelectionRevisits = -1 });
    }

    [Fact]
    public void WithExpression_ChainsEveryBoundTogether()
    {
        var options = new PlannerOptions()
            with
        {
            MaxIterations = 1,
            MaxNodesCreated = 2,
            MaxGroundSteps = 3,
            Timeout = TimeSpan.FromSeconds(1),
            MaxPlanLength = 1,
            Strategy = PlanningStrategy.Forward,
        };

        Assert.Equal(1, options.MaxIterations);
        Assert.Equal(2, options.MaxNodesCreated);
        Assert.Equal(3, options.MaxGroundSteps);
        Assert.Equal(TimeSpan.FromSeconds(1), options.Timeout);
        Assert.Equal(1, options.MaxPlanLength);
        Assert.Same(PlanningStrategy.Forward, options.Strategy);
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