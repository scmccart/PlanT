using System.Linq;

using Planter.Planning;

using Xunit;
using Xunit.Sdk;

namespace Planter.ScenarioTests;

/// <summary>
/// The runner's own <c>nodeLimitReached</c> check (specs/scenario-corpus, "The format expresses the
/// created-node limit"). They feed <see cref="ExpectationChecker.Check"/> synthetic scenarios and
/// assert on whether it accepts them; the corpus itself holds no scenario that uses the new option
/// yet.
/// </summary>
public class ExpectationCheckerTests
{
    private const string NodeLimit = """{ "kind": "failure", "failureKind": "nodeLimitReached" }""";

    private const string IterationLimit = """{ "kind": "failure", "failureKind": "iterationLimitReached" }""";

    /// <summary>
    /// The <c>Fill</c> world (<c>corpus/FORMAT.md</c> and the created-node-limit design): no facts,
    /// one schema adding <c>done</c>, <c>p(a)</c> and <c>p(b)</c>, goal <c>done</c> plus
    /// <paramref name="n"/> conditions <c>p(?v1)</c> to <c>p(?vn)</c>, so one expansion has
    /// <c>3^n</c> children.
    /// </summary>
    private static string FillScenarioJson(int n, string options, string expect)
    {
        var goal = string.Join(", ", Enumerable.Range(1, n).Select(index => $"\"p(?v{index})\"").Prepend("\"done\""));
        return $$"""
            {
              "name": "fill",
              "facts": [],
              "schemas": [ { "name": "Fill", "add": ["done", "p(a)", "p(b)"], "cost": 1 } ],
              "goal": [{{goal}}],
              "options": { "strategy": "backward"{{(options.Length == 0 ? "" : ", ")}}{{options}} },
              "expect": {{expect}}
            }
            """;
    }

    private static void Check(string json) =>
        ExpectationChecker.Check("fill", ScenarioLoader.Parse("fill.json", "fill", json));

    private static XunitException Rejected(string json) =>
        Assert.ThrowsAny<XunitException>(() => Check(json));

    [Fact]
    public void NodeLimitReached_AcceptsTheLimitTheScenarioSet()
    {
        // 243 children and a limit of 5: the planner stops at 5 created, which is the limit.
        Check(FillScenarioJson(5, "\"maxNodesCreated\": 243", NodeLimit));
        Check(FillScenarioJson(5, "\"maxNodesCreated\": 5", NodeLimit));
    }

    [Fact]
    public void NodeLimitReached_AcceptsALimitOfZero()
    {
        Check(FillScenarioJson(2, "\"maxNodesCreated\": 0", NodeLimit));
    }

    /// <summary>Scenario "Nodes created checked with the kind": no option, so the runner requires 200,000, which is what 3^12 children create.</summary>
    [Fact]
    public void NodeLimitReached_AcceptsTheLibraryDefaultWhenNoneIsSet()
    {
        Check(FillScenarioJson(12, string.Empty, NodeLimit));
    }

    [Fact]
    public void NodeLimitReached_IsRejected_WhenThePlannerReturnsTheIterationCap()
    {
        // maxIterations 0 trips the iteration cap before the root is expanded.
        var rejection = Rejected(FillScenarioJson(2, "\"maxIterations\": 0", NodeLimit));

        Assert.Contains(nameof(PlanningFailureKind.NodeLimitReached), rejection.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(PlanningFailureKind.IterationLimitReached), rejection.Message, StringComparison.Ordinal);
    }

    /// <summary>Scenario "Failure kind expected".</summary>
    [Fact]
    public void IterationLimit_IsRejected_WhenTheNodeLimitTrips()
    {
        var rejection = Rejected(FillScenarioJson(2, "\"maxNodesCreated\": 5", IterationLimit));

        Assert.Contains(nameof(PlanningFailureKind.IterationLimitReached), rejection.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(PlanningFailureKind.NodeLimitReached), rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NodeLimitReached_IsRejected_WhenThePlannerReturnsAPlan()
    {
        // 244 nodes are exactly enough, so the planner returns the plan.
        var rejection = Rejected(FillScenarioJson(5, "\"maxNodesCreated\": 244", NodeLimit));

        Assert.Contains("returned a plan", rejection.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Plan_IsAccepted_WithExactlyEnoughNodes()
    {
        // The pin is checked under eleven candidate orderings; the world has no facts, so all
        // eleven agree.
        const string expect = """{ "kind": "plan", "steps": ["Fill"], "totalCost": 1, "nodesExpanded": 2 }""";

        Check(FillScenarioJson(5, "\"maxNodesCreated\": 244", expect));
    }

    [Fact]
    public void NodeLimitReached_WithANodesExpandedPin_IsCheckedUnderEveryOrdering()
    {
        const string expect = """{ "kind": "failure", "failureKind": "nodeLimitReached", "nodesExpanded": 1 }""";

        Check(FillScenarioJson(5, "\"maxNodesCreated\": 243", expect));

        var wrong = Rejected(FillScenarioJson(5, "\"maxNodesCreated\": 243", expect.Replace("\"nodesExpanded\": 1", "\"nodesExpanded\": 2", StringComparison.Ordinal)));
        Assert.Contains("nodesExpanded", wrong.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The planner never returns a node-limit failure whose count differs from the limit, so the
    /// comparison itself is exercised directly with the numbers a defective planner would report.
    /// </summary>
    [Theory]
    [InlineData(243, 243, true)]
    [InlineData(200_000, 200_000, true)]
    [InlineData(0, 0, true)]
    [InlineData(243, 242, false)]
    [InlineData(243, 244, false)]
    [InlineData(null, 5, false)]
    public void CheckNodesCreatedAtTheLimit_RequiresTheCountToEqualTheLimitInForce(int? limit, int created, bool accepted)
    {
        var rejection = Record.Exception(() => ExpectationChecker.CheckNodesCreatedAtTheLimit(
            "fill", PlanningFailureKind.NodeLimitReached, limit, created));

        if (accepted)
        {
            Assert.Null(rejection);
            return;
        }

        var failure = Assert.IsAssignableFrom<XunitException>(rejection);
        Assert.Contains("Scenario 'fill'", failure.Message, StringComparison.Ordinal);
        Assert.Contains($"got {created}", failure.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PlanningFailureKind.SearchExhausted)]
    [InlineData(PlanningFailureKind.IterationLimitReached)]
    [InlineData(PlanningFailureKind.TimeoutReached)]
    [InlineData(PlanningFailureKind.Cancelled)]
    [InlineData(PlanningFailureKind.UngroundPlanStep)]
    public void CheckNodesCreatedAtTheLimit_IgnoresEveryOtherKind(PlanningFailureKind kind)
    {
        ExpectationChecker.CheckNodesCreatedAtTheLimit("fill", kind, 243, 7);
    }
}