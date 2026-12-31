using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// Epic 04 Task 6: the three search-guidance seams end to end — the pluggable
/// <see cref="BackwardStrategy.Heuristic"/>, candidate ordering (per-call
/// <see cref="BackwardStrategy.CandidateOrdering"/> and <see cref="State"/>'s own default), and
/// <see cref="ActionCost"/> (static and computed, two-phase). These seams are all implemented by
/// Tasks 2–5; this file pins their observable behavior rather than adding new planner code.
/// </summary>
public class PlannerGuidanceTests
{
    // Same construction as PlannerTests' worked-trace pin. With no candidate ordering the planner
    // tries the mature/1 facts in the canonical condition order and chops birch7, so a test that
    // wants oak3, or that shows an ordering deciding, supplies one explicitly.
    private static readonly IComparer<GroundFact> PreferOak3 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

    private static readonly IComparer<GroundFact> PreferBirch7 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));

    [Fact]
    public void Plan_ConstantZeroHeuristic_FindsTheSamePlanButChangesExpansionCount()
    {
        // Both runs use the same CandidateOrdering, the worked trace's, so only the heuristic
        // varies and both commit to oak3.
        var goal = Goal.Of(new Fact("hasFirewood"));

        var defaultResult = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            TestOptions.Ordered(PreferOak3),
            TestContext.Current.CancellationToken);

        var dijkstraResult = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            TestOptions.Backward with
            {
                Strategy = PlanningStrategy.Backward with
                {
                    CandidateOrdering = PreferOak3,
                    Heuristic = static (_, _, _) => 0,
                },
            },
            TestContext.Current.CancellationToken);

        Assert.True(defaultResult.IsSuccess);
        Assert.True(dijkstraResult.IsSuccess);
        Assert.Equal(defaultResult.Value.Plan, dijkstraResult.Value.Plan);
        Assert.True(dijkstraResult.Value.Diagnostics.NodesExpanded >= defaultResult.Value.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_DefaultHeuristicNonAdmissibleCase_OneOperatorAchievingTwoConditions_StillPlans()
    {
        // AchieveBoth's add list satisfies BOTH goal conditions at once, so the true cost to solve
        // this problem is 1 operator application — and, since Epic 14 (ADR-0008 decision 1), the
        // planner now recognizes that reuse: a regress move discharges every open condition the
        // chosen instance's add list achieves, not only the selected one, so the single
        // AchieveBoth application discharges both A and B in the same node. The heuristic is
        // still not strictly admissible (it counts 2 open conditions up front, an overestimate
        // relative to what one shared instance can do — docs/designs/planner.md's documented
        // non-admissibility) but the search no longer pays for that overestimate here: it finds
        // the actually-cheapest plan, one step at cost 1, not merely a sound one.
        var achieveBoth = new OperatorSchema(
            "AchieveBoth", parameters: [], preconditions: [], addList: [new Fact("A"), new Fact("B")], deleteList: [],
            cost: new StaticCost(new Cost(1)));
        var schemas = PlanAssertions.CreateSchemas(achieveBoth);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var result = Planner.Plan(State.Empty, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        PlanAssertions.AssertPlanIsSound(State.Empty, plan);
        var step = Assert.Single(plan.Steps);
        Assert.Equal("AchieveBoth", step.SchemaName);
        Assert.Equal(new Cost(1), plan.TotalCost);
    }

    [Fact]
    public void Plan_CandidateOrdering_PerCall_FlipsTheCommittedBindingToOak3()
    {
        // With no ordering the planner chops birch7, the first tree in the canonical order, so an
        // ordering that prefers oak3 is the one that shows the ordering deciding.
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            TestOptions.Ordered(PreferOak3),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var chopLog = Assert.Single(plan.Steps, static step => step.SchemaName == "ChopLog");
        var makeFirewood = Assert.Single(plan.Steps, static step => step.SchemaName == "MakeFirewood");
        Assert.Equal(Constant.Of("oak3"), Assert.Single(chopLog.Arguments));
        Assert.Equal(Constant.Of("oak3"), Assert.Single(makeFirewood.Arguments));
    }

    [Fact]
    public void Plan_CandidateOrdering_PerCall_ReplacesAStateDefaultThatPrefersTheOtherTree()
    {
        // The state's default prefers oak3 and the call's ordering prefers birch7. The call's
        // ordering takes the default's place; the default is not a second key.
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState.WithDefaultOrdering(PreferOak3),
            FirewoodDomain.Schemas,
            goal,
            TestOptions.Ordered(PreferBirch7),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var chopLog = Assert.Single(result.Value.Plan.Steps, static step => step.SchemaName == "ChopLog");
        Assert.Equal(Constant.Of("birch7"), Assert.Single(chopLog.Arguments));
    }

    [Fact]
    public void Plan_CandidateOrdering_StateDefault_FlipsTheCommittedBindingWithNoPerCallOrdering()
    {
        // No BackwardStrategy.CandidateOrdering at all here — the state's own default is the only
        // ordering in play, proving the Match fall-through (Epic 02's seam) observed end to end
        // through the planner rather than directly against State.Match. The default prefers oak3
        // because the planner chops birch7 when nothing is ordered, so a default that preferred
        // birch7 would show nothing.
        var stateWithDefaultOrdering = FirewoodDomain.InitialState.WithDefaultOrdering(PreferOak3);
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            stateWithDefaultOrdering,
            FirewoodDomain.Schemas,
            goal,
            TestOptions.Backward,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var chopLog = Assert.Single(plan.Steps, static step => step.SchemaName == "ChopLog");
        var makeFirewood = Assert.Single(plan.Steps, static step => step.SchemaName == "MakeFirewood");
        Assert.Equal(Constant.Of("oak3"), Assert.Single(chopLog.Arguments));
        Assert.Equal(Constant.Of("oak3"), Assert.Single(makeFirewood.Arguments));
    }

    [Fact]
    public void Plan_CheaperOperatorAchievingTheSameCondition_Wins()
    {
        var cheap = new OperatorSchema(
            "Cheap", parameters: [], preconditions: [], addList: [new Fact("X")], deleteList: [],
            cost: new StaticCost(new Cost(1)));
        var expensive = new OperatorSchema(
            "Expensive", parameters: [], preconditions: [], addList: [new Fact("X")], deleteList: [],
            cost: new StaticCost(new Cost(10)));
        var schemas = PlanAssertions.CreateSchemas(cheap, expensive);
        var goal = Goal.Of(new Fact("X"));

        var result = Planner.Plan(State.Empty, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Value.Plan.Steps);
        Assert.Equal("Cheap", step.SchemaName);
        Assert.Equal(new Cost(1), result.Value.Plan.TotalCost);
    }

    [Fact]
    public void Plan_ComputedCost_TwoPhaseEvaluation_RegressTimeEstimateVsGroundReEvaluation()
    {
        // A ComputedCost gets the step's arguments under the operator's own parameter names, so one
        // delegate serves every standardize-apart copy of its schema. At regress time the tree is
        // not yet known; once the precondition resolves against a fact, it is.
        var g = new Variable("g");
        var tree = new Variable("tree");
        var calls = new List<(StepArgument Tree, State State)>();

        var computedCost = new ComputedCost((arguments, state) =>
        {
            var argument = arguments.Get("tree");
            calls.Add((argument, state));
            return argument.KnownValue switch
            {
                Constant c when c.Equals(Constant.Of("oak3")) => new Cost(5),
                Constant c when c.Equals(Constant.Of("birch7")) => new Cost(2),
                _ => new Cost(1), // not yet known: the lower-bound estimate.
            };
        });
        var chop = new OperatorSchema(
            "Chop", parameters: [tree], preconditions: [new Fact("mature", tree)], addList: [new Fact("log", tree)],
            deleteList: [], cost: computedCost);
        var schemas = PlanAssertions.CreateSchemas(chop);
        var initialState = State.From(
            [new GroundFact("mature", Constant.Of("oak3")), new GroundFact("mature", Constant.Of("birch7"))]);
        var goal = Goal.Of(new Fact("log", g));

        var result = Planner.Plan(
            initialState, schemas, goal, TestOptions.Ordered(PreferOak3), TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var step = Assert.Single(plan.Steps);
        Assert.Equal(Constant.Of("oak3"), Assert.Single(step.Arguments));

        // The two-phase scheme, pinned observably: the regress-time call saw the tree not yet known
        // and returned the lower-bound estimate 1. That value guided g, and is not what the
        // reported plan carries. The re-evaluation on the final arguments sees oak3 and returns 5,
        // and that is what PlanStep.Cost and TotalCost report.
        Assert.Contains(calls, call => call.Tree is NotYetKnownArgument);
        Assert.Equal(new Cost(5), step.Cost);
        Assert.Equal(new Cost(5), plan.TotalCost);
        Assert.All(calls, call => Assert.Same(initialState, call.State));
    }

    [Fact]
    public void Plan_DefaultCost_MakesTotalCostEqualPlanLength()
    {
        var schemaA = new OperatorSchema("SchemaA", parameters: [], preconditions: [], addList: [new Fact("A")], deleteList: []);
        var schemaB = new OperatorSchema("SchemaB", parameters: [], preconditions: [], addList: [new Fact("B")], deleteList: []);
        var schemas = PlanAssertions.CreateSchemas(schemaA, schemaB);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var result = Planner.Plan(State.Empty, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(result.Value.Plan.Steps.Length, result.Value.Plan.TotalCost.Value);
    }
}