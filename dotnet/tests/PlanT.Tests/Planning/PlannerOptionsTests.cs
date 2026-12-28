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
        Assert.Null(new PlannerOptions().MaxSelectionRevisits);

        var options = new PlannerOptions() with { MaxSelectionRevisits = 3 };
        Assert.Equal(3, options.MaxSelectionRevisits);

        options = options with { MaxSelectionRevisits = 0 };
        Assert.Equal(0, options.MaxSelectionRevisits);

        options = options with { MaxSelectionRevisits = null };
        Assert.Null(options.MaxSelectionRevisits);
    }

    [Fact]
    public void Construction_NegativeMaxSelectionRevisits_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(static () => new PlannerOptions { MaxSelectionRevisits = -1 });
        Assert.Throws<ArgumentOutOfRangeException>(static () => new PlannerOptions() with { MaxSelectionRevisits = -1 });
    }

    [Fact]
    public void WithExpression_ChainsEveryBoundTogether()
    {
        var options = new PlannerOptions()
            with
        {
            MaxIterations = 1,
            MaxNodesCreated = 2,
            Timeout = TimeSpan.FromSeconds(1),
            MaxPlanLength = 1,
            BranchOverTiedConditions = true,
        };

        Assert.Equal(1, options.MaxIterations);
        Assert.Equal(2, options.MaxNodesCreated);
        Assert.Equal(TimeSpan.FromSeconds(1), options.Timeout);
        Assert.Equal(1, options.MaxPlanLength);
        Assert.True(options.BranchOverTiedConditions);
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