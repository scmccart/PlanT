using Planter.Planning;
using Planter.Terms;

namespace Planter.Tests.Fixtures;

/// <summary>Options for the tests of the backward search, which name their strategy.</summary>
public static class TestOptions
{
    /// <summary>The library's limits with the backward search.</summary>
    public static PlannerOptions Backward { get; } = new() { Strategy = PlanningStrategy.Backward };

    /// <summary>The backward search with a candidate ordering.</summary>
    public static PlannerOptions Ordered(IComparer<GroundFact>? ordering) =>
        Backward with { Strategy = PlanningStrategy.Backward with { CandidateOrdering = ordering } };
}