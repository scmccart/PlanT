using System.Linq;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.Plans;
using PlanT.States;
using PlanT.Terms;
using PlanT.Tests.Fixtures;
using PlanT.Unification;

using Xunit;

namespace PlanT.Tests.Planning;

/// <summary>
/// Epic 04 Task 6: the three search-guidance seams end to end — the pluggable
/// <see cref="PlannerOptions.Heuristic"/>, candidate ordering (per-call
/// <see cref="PlannerOptions.CandidateOrdering"/> and <see cref="State"/>'s own default), and
/// <see cref="ActionCost"/> (static and computed, two-phase). These seams are all implemented by
/// Tasks 2–5; this file pins their observable behavior rather than adding new planner code.
/// </summary>
public class PlannerGuidanceTests
{
    // Same construction as PlannerTests' worked-trace pin: the mature/1 bucket's default
    // enumeration order is not guaranteed stable across process runs (string hash randomization),
    // so tests that care which of two candidate trees gets chosen supply an explicit ordering
    // rather than relying on it.
    private static readonly IComparer<GroundFact> PreferOak3 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

    private static readonly IComparer<GroundFact> PreferBirch7 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));

    private static SchemaSet CreateSchemas(params OperatorSchema[] schemas)
    {
        var result = SchemaSet.Create(schemas);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"Test schema set failed validation: {string.Join("; ", result.Error.Select(static e => e.Message))}");
    }

    // Folds state.Apply across the returned plan from s0 — same minimal soundness check used in
    // PlannerClobberTests, reproduced locally since the full suite-wide harness is Task 7's.
    private static void AssertPlanIsSound(State initialState, Plan plan)
    {
        var state = initialState;
        foreach (var step in plan.Steps)
        {
            Assert.All(step.Preconditions, fact => Assert.True(
                state.Contains(fact), $"Precondition '{fact}' of step '{step}' did not hold before it applied."));
            state = state.Apply(step.DeleteList, step.AddList);
        }

        Assert.True(plan.Goal.IsSatisfiedBy(state, out _), "The plan's goal did not hold in the final state.");
    }

    [Fact]
    public void Plan_ConstantZeroHeuristic_FindsTheSamePlanButChangesExpansionCount()
    {
        // Pin CandidateOrdering identically for both runs so only the heuristic varies — otherwise
        // the mature/1 default-enumeration nondeterminism could make two runs disagree on which
        // tree they commit to, unrelated to the heuristic itself.
        var goal = Goal.Of(new Fact("hasFirewood"));

        var defaultResult = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            new PlannerOptions { CandidateOrdering = PreferOak3 },
            TestContext.Current.CancellationToken);

        var dijkstraResult = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            new PlannerOptions { CandidateOrdering = PreferOak3, Heuristic = static (_, _, _) => 0 },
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
        // this problem is 1 operator application — but UnsatisfiedConditionCount counts 2 open
        // conditions up front (an overestimate relative to what a single shared instance could
        // do), pinning docs/designs/planner.md's documented non-admissibility. The search still
        // finds a sound plan; it is simply not the theoretically cheapest one, because regression
        // treats each open condition as a separate resolution target rather than recognizing reuse.
        var achieveBoth = new OperatorSchema(
            "AchieveBoth", parameters: [], preconditions: [], addList: [new Fact("A"), new Fact("B")], deleteList: [],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(achieveBoth);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var result = Planner.Plan(State.Empty, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        AssertPlanIsSound(State.Empty, result.Value.Plan);
        Assert.All(result.Value.Plan.Steps, step => Assert.Equal("AchieveBoth", step.SchemaName));
    }

    [Fact]
    public void Plan_CandidateOrdering_PerCall_FlipsTheCommittedBindingToBirch7()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            FirewoodDomain.InitialState,
            FirewoodDomain.Schemas,
            goal,
            new PlannerOptions { CandidateOrdering = PreferBirch7 },
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var chopLog = Assert.Single(plan.Steps, static step => step.SchemaName == "ChopLog");
        var makeFirewood = Assert.Single(plan.Steps, static step => step.SchemaName == "MakeFirewood");
        Assert.Equal(Constant.Of("birch7"), Assert.Single(chopLog.Arguments));
        Assert.Equal(Constant.Of("birch7"), Assert.Single(makeFirewood.Arguments));
    }

    [Fact]
    public void Plan_CandidateOrdering_StateDefault_FlipsTheCommittedBindingWithNoPerCallOrdering()
    {
        // No PlannerOptions.CandidateOrdering at all here — the state's own default is the only
        // ordering in play, proving the Match fall-through (Epic 02's seam) observed end to end
        // through the planner rather than directly against State.Match.
        var stateWithDefaultOrdering = FirewoodDomain.InitialState.WithDefaultOrdering(PreferBirch7);
        var goal = Goal.Of(new Fact("hasFirewood"));

        var result = Planner.Plan(
            stateWithDefaultOrdering, FirewoodDomain.Schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var chopLog = Assert.Single(plan.Steps, static step => step.SchemaName == "ChopLog");
        var makeFirewood = Assert.Single(plan.Steps, static step => step.SchemaName == "MakeFirewood");
        Assert.Equal(Constant.Of("birch7"), Assert.Single(chopLog.Arguments));
        Assert.Equal(Constant.Of("birch7"), Assert.Single(makeFirewood.Arguments));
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
        var schemas = CreateSchemas(cheap, expensive);
        var goal = Goal.Of(new Fact("X"));

        var result = Planner.Plan(State.Empty, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var step = Assert.Single(result.Value.Plan.Steps);
        Assert.Equal("Cheap", step.SchemaName);
        Assert.Equal(new Cost(1), result.Value.Plan.TotalCost);
    }

    [Fact]
    public void Plan_ComputedCost_TwoPhaseEvaluation_RegressTimeEstimateVsGroundReEvaluation()
    {
        // A ComputedCost's Func is reused verbatim across every standardize-apart copy of its
        // schema (OperatorSchema.StandardizeApart transfers Cost untouched), so it cannot close
        // over the schema's OWN renamed parameter — that identity does not exist yet when the
        // delegate is authored. It CAN close over a variable that never gets renamed at all: the
        // goal's own `g`, unified directly against Chop's add effect at regress time. Substitution
        // is a persistent chain (Task 1), so Walk(g) follows g -> tree(renamed) -> (eventually) a
        // constant, once the schema's own precondition resolves against a specific fact — letting
        // one delegate observe "my chosen tree" despite never seeing its renamed identity directly.
        var g = new Variable("g");
        var tree = new Variable("tree");
        var calls = new List<(Substitution Bindings, State State)>();

        var computedCost = new ComputedCost((bindings, state) =>
        {
            calls.Add((bindings, state));
            return bindings.Walk(g) switch
            {
                Constant c when c.Equals(Constant.Of("oak3")) => new Cost(5),
                Constant c when c.Equals(Constant.Of("birch7")) => new Cost(2),
                _ => new Cost(1), // still a Variable: unbound at this evaluation — the lower-bound estimate.
            };
        });
        var chop = new OperatorSchema(
            "Chop", parameters: [tree], preconditions: [new Fact("mature", tree)], addList: [new Fact("log", tree)],
            deleteList: [], cost: computedCost);
        var schemas = CreateSchemas(chop);
        var initialState = State.From(
            [new GroundFact("mature", Constant.Of("oak3")), new GroundFact("mature", Constant.Of("birch7"))]);
        var goal = Goal.Of(new Fact("log", g));

        var result = Planner.Plan(
            initialState, schemas, goal, new PlannerOptions { CandidateOrdering = PreferOak3 }, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var step = Assert.Single(plan.Steps);
        Assert.Equal(Constant.Of("oak3"), Assert.Single(step.Arguments));

        // The two-phase scheme, pinned observably: the regress-time call saw tree unbound (a
        // Variable) and returned the lower-bound estimate 1 — that value guided g, and is NOT
        // what the reported plan carries. The re-evaluation under the final ground substitution
        // sees oak3 and returns 5, and THAT is what PlanStep.Cost/TotalCost report.
        Assert.Contains(calls, call => call.Bindings.Walk(g) is Variable);
        Assert.Equal(new Cost(5), step.Cost);
        Assert.Equal(new Cost(5), plan.TotalCost);
        Assert.All(calls, call => Assert.Same(initialState, call.State));
    }

    [Fact]
    public void Plan_DefaultCost_MakesTotalCostEqualPlanLength()
    {
        var schemaA = new OperatorSchema("SchemaA", parameters: [], preconditions: [], addList: [new Fact("A")], deleteList: []);
        var schemaB = new OperatorSchema("SchemaB", parameters: [], preconditions: [], addList: [new Fact("B")], deleteList: []);
        var schemas = CreateSchemas(schemaA, schemaB);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var result = Planner.Plan(State.Empty, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(result.Value.Plan.Steps.Length, result.Value.Plan.TotalCost.Value);
    }
}