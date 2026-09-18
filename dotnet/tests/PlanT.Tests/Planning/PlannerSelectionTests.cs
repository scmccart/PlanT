using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.Plans;
using PlanT.States;
using PlanT.Terms;
using PlanT.Tests.Fixtures;

using Xunit;

namespace PlanT.Tests.Planning;

/// <summary>
/// Epic 14 Task 5 (ADR-0008 decisions 3, 4, 5, 6; mirroring the Rust port's Task 3, committed as
/// <c>0052f7f</c>): consumer-first condition selection, the destroyers-first tie-break,
/// <see cref="PlannerOptions.BranchOverTiedConditions"/>, and canonical-order diagnostics.
/// Selection is a function of the open condition SET, the initial state, and the schemas — never
/// of the order a host writes a goal's conditions in.
/// </summary>
public class PlannerSelectionTests
{
    // --- direct Planner.SelectConditions probes ---

    [Fact]
    public void SelectConditions_Default_PicksTheConsumerRegardlessOfGoalOrder()
    {
        // Both conditions tie at one candidate; hasFirewood's achiever MakeFirewood needs log/1,
        // which felled(tree7)'s achiever ChopLog supplies, so hasFirewood (the consumer) is
        // regressed first — by INDEX, not by value, so the winner tracks whichever position
        // hasFirewood occupies.
        var tables = Planner.BuildSelectionTables(WoodcutterDomain.InitialState, WoodcutterDomain.Schemas);

        var forward = ImmutableList.Create(
            new Fact("hasFirewood"),
            new Fact("felled", Constant.Of("tree7")));
        Assert.Equal([0], Planner.SelectConditions(forward, tables, branch: false));

        var reversed = ImmutableList.Create(
            new Fact("felled", Constant.Of("tree7")),
            new Fact("hasFirewood"));
        Assert.Equal([1], Planner.SelectConditions(reversed, tables, branch: false));
    }

    [Fact]
    public void SelectConditions_Branching_ReturnsEveryTiedConditionInCanonicalOrder()
    {
        // With the option set, both tied conditions are returned, sorted into the canonical order
        // (ConditionOrder.CompareConditions) — not by score, and not by original position.
        // Canonically "felled" < "hasFirewood" (functor comparison), so felled(tree7) sorts first
        // no matter which position it started at.
        var tables = Planner.BuildSelectionTables(WoodcutterDomain.InitialState, WoodcutterDomain.Schemas);

        var forward = ImmutableList.Create(
            new Fact("hasFirewood"),
            new Fact("felled", Constant.Of("tree7")));
        Assert.Equal([1, 0], Planner.SelectConditions(forward, tables, branch: true));

        var reversed = ImmutableList.Create(
            new Fact("felled", Constant.Of("tree7")),
            new Fact("hasFirewood"));
        Assert.Equal([0, 1], Planner.SelectConditions(reversed, tables, branch: true));
    }

    // --- end-to-end: order independence and canonical diagnostics ---

    [Fact]
    public void Plan_ReversedWoodcutterGoal_ReturnsTheSamePlanCostAndNodeCount()
    {
        // Design Spec Deltas, "A reversed goal returns the same plan": selection is a function of
        // the open SET, never of the order a host wrote the goal in.
        var forwardGoal = Goal.Of(new Fact("hasFirewood"), new Fact("felled", Constant.Of("tree7")));
        var reversedGoal = Goal.Of(new Fact("felled", Constant.Of("tree7")), new Fact("hasFirewood"));

        var forward = Planner.Plan(
            WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, forwardGoal, cancellationToken: TestContext.Current.CancellationToken);
        var reversed = Planner.Plan(
            WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, reversedGoal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(forward.IsSuccess);
        Assert.True(reversed.IsSuccess);

        Assert.Equal(
            forward.Value.Plan.Steps.Select(static step => (step.SchemaName, step.Arguments)),
            reversed.Value.Plan.Steps.Select(static step => (step.SchemaName, step.Arguments)));
        Assert.Equal(forward.Value.Plan.TotalCost, reversed.Value.Plan.TotalCost);
        Assert.Equal(forward.Value.Diagnostics.NodesExpanded, reversed.Value.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_BoundTrippedFailure_ReportsClosestGoalSetInCanonicalOrderForBothGoalOrders()
    {
        // Design Spec Deltas, "Two goal orders produce identical diagnostics": a search that trips
        // a bound before any expansion reports the root's open set — the goal's own conditions —
        // sorted into the canonical order, so two goal orders read identically.
        var options = new PlannerOptions { MaxIterations = 0 };
        var forwardGoal = Goal.Of(new Fact("hasFirewood"), new Fact("felled", Constant.Of("tree7")));
        var reversedGoal = Goal.Of(new Fact("felled", Constant.Of("tree7")), new Fact("hasFirewood"));

        var forward = Planner.Plan(
            WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, forwardGoal, options, TestContext.Current.CancellationToken);
        var reversed = Planner.Plan(
            WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, reversedGoal, options, TestContext.Current.CancellationToken);

        Assert.False(forward.IsSuccess);
        Assert.False(reversed.IsSuccess);

        Assert.Equal(forward.Error.Diagnostics.ClosestGoalSet, reversed.Error.Diagnostics.ClosestGoalSet);
        Assert.Equal(
            [new Fact("felled", Constant.Of("tree7")), new Fact("hasFirewood")],
            forward.Error.Diagnostics.ClosestGoalSet);
    }

    // --- the two-regressions-deep domain (design "What the spike measured", case K) ---

    private static readonly Variable LogVariable = new("log");
    private static readonly Variable PlankVariable = new("plank");

    private static OperatorSchema MakePlankSchema() => new(
        "MakePlank",
        parameters: [LogVariable],
        preconditions: [new Fact("log", LogVariable)],
        addList: [new Fact("plank", LogVariable)],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    private static OperatorSchema MakeFirewoodFromPlankSchema() => new(
        "MakeFirewood",
        parameters: [PlankVariable],
        preconditions: [new Fact("plank", PlankVariable)],
        addList: [new Fact("hasFirewood")],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    private static SchemaSet TwoRegressionsDeepSchemas() => CreateSchemas(
        WoodcutterDomain.GetAxe, WoodcutterDomain.ChopLog, MakePlankSchema(), MakeFirewoodFromPlankSchema());

    private static Goal TwoRegressionsDeepGoal() =>
        Goal.Of(new Fact("hasFirewood"), new Fact("felled", Constant.Of("tree0")));

    [Fact]
    public void Plan_TheDefaultRuleCannotSeeAReuseOpportunityTwoRegressionsDeep()
    {
        // Design Spec Deltas, "The rule is a heuristic with a stated limit": neither tied
        // condition's achiever supplies the other's precondition directly (the connection runs
        // through log/1, two regressions away), so the consumer-first score is 0/0 and the
        // canonical fallback picks felled(tree0) first, which forces ChopLog(tree0) and protects
        // mature(tree0) before log(?log) is ever reached — clobbering every later attempt to chop
        // again for the plank chain.
        var schemas = TwoRegressionsDeepSchemas();
        var goal = TwoRegressionsDeepGoal();

        var result = Planner.Plan(
            WoodcutterDomain.SingleTreeInitialState, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        Assert.Equal(7, result.Error.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_TheOptionRecoversThePlanTheDefaultRuleMisses()
    {
        var schemas = TwoRegressionsDeepSchemas();
        var goal = TwoRegressionsDeepGoal();
        var options = new PlannerOptions { BranchOverTiedConditions = true };

        var result = Planner.Plan(
            WoodcutterDomain.SingleTreeInitialState, schemas, goal, options, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;

        Assert.Equal(["GetAxe", "ChopLog", "MakePlank", "MakeFirewood"], plan.Steps.Select(static step => step.SchemaName));
        Assert.Equal(Constant.Of("tree0"), Assert.Single(plan.Steps[1].Arguments));
        Assert.Equal(Constant.Of("tree0"), Assert.Single(plan.Steps[2].Arguments));
        Assert.Equal(new Cost(8), plan.TotalCost);
    }

    // --- destroyers-first tie-break (ADR-0008 decision 3 amendment) ---

    // State {s, m}; MakeZed (pre s, adds zed, deletes m); MakeAlpha (pre m, adds alpha). Both zed
    // and alpha tie at one candidate and score 0 under the consumer-first rule (no reuse
    // relationship exists between them), so without a further tie-break the canonical comparator
    // alone would pick alpha ("alpha" < "zed") for EVERY goal order. The FIRST-regressed
    // condition's achiever becomes the LAST plan step (regress prepends), so picking alpha first
    // makes MakeAlpha the last step — but MakeAlpha needs m, and the earlier MakeZed step (needed
    // for zed) deletes m, so that route always clobbers. Destroyers-first breaks the tie the other
    // way: MakeZed's achiever deletes m, which MakeAlpha's achiever needs as a precondition, so
    // zed is preferred and regressed first, making MakeZed the LAST step — MakeAlpha, MakeZed at
    // cost 2.
    private static OperatorSchema MakeZedSchema() => new(
        "MakeZed",
        parameters: [],
        preconditions: [new Fact("s")],
        addList: [new Fact("zed")],
        deleteList: [new Fact("m")],
        cost: new StaticCost(new Cost(1)));

    private static OperatorSchema MakeAlphaSchema() => new(
        "MakeAlpha",
        parameters: [],
        preconditions: [new Fact("m")],
        addList: [new Fact("alpha")],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    private static SchemaSet ZedAlphaSchemas() => CreateSchemas(MakeZedSchema(), MakeAlphaSchema());

    private static State ZedAlphaState() => State.From([new GroundFact("s"), new GroundFact("m")]);

    [Fact]
    public void Plan_DestroyersFirstRecoversTheZedAlphaPlanForBothGoalOrders()
    {
        var state = ZedAlphaState();
        var schemas = ZedAlphaSchemas();

        foreach (var goalConditions in new[]
        {
            new[] { new Fact("zed"), new Fact("alpha") },
            new[] { new Fact("alpha"), new Fact("zed") },
        })
        {
            var goal = Goal.Of(goalConditions);
            var result = Planner.Plan(state, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess, $"expected a plan for {string.Join(", ", goalConditions.Select(static f => f.Functor))}");
            var plan = result.Value.Plan;

            Assert.Equal(["MakeAlpha", "MakeZed"], plan.Steps.Select(static step => step.SchemaName));
            Assert.Equal(new Cost(2), plan.TotalCost);
        }
    }

    [Fact]
    public void Plan_WoodcutterThreeConditionGoalIsOrderIndependentAcrossAllSixPermutationsWithBranching()
    {
        // Design "Error Handling Strategy" / "User-visible failures" is explicit that this
        // three-condition goal is NOT recovered by the default rule even with destroyers-first: a
        // genuine three-way tie at the root (hasFirewood, felled(tree7), and hasAxe all tie at one
        // candidate) gives felled and hasFirewood an EQUAL consumer score and an equal destroy
        // score, so the canonical fallback commits to felled first for every order, which forces a
        // second, independent ChopLog instance the conservative clobber check then prunes.
        // BranchOverTiedConditions recovers it in all six orderings instead.
        var options = new PlannerOptions { BranchOverTiedConditions = true };
        var conditions = new[]
        {
            new Fact("hasFirewood"),
            new Fact("felled", Constant.Of("tree7")),
            new Fact("hasAxe"),
        };

        var permutations = new[]
        {
            new[] { 0, 1, 2 },
            new[] { 0, 2, 1 },
            new[] { 1, 0, 2 },
            new[] { 1, 2, 0 },
            new[] { 2, 0, 1 },
            new[] { 2, 1, 0 },
        };

        (ImmutableArray<PlanStep> Steps, Cost TotalCost, int NodesExpanded)? reference = null;

        foreach (var permutation in permutations)
        {
            var goal = Goal.Of(permutation.Select(index => conditions[index]).ToArray());
            var result = Planner.Plan(
                WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, goal, options, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess, $"expected a plan for order {string.Join(",", permutation)}");
            var plan = result.Value.Plan;
            var thisNodesExpanded = result.Value.Diagnostics.NodesExpanded;

            if (reference is null)
            {
                reference = (plan.Steps, plan.TotalCost, thisNodesExpanded);
            }
            else
            {
                Assert.Equal(reference.Value.Steps.Select(static s => (s.SchemaName, s.Arguments)), plan.Steps.Select(static s => (s.SchemaName, s.Arguments)));
                Assert.Equal(reference.Value.TotalCost, plan.TotalCost);
                Assert.Equal(reference.Value.NodesExpanded, thisNodesExpanded);
            }
        }

        var (steps, totalCost, nodesExpanded) = reference!.Value;
        Assert.Equal(["GetAxe", "ChopLog", "MakeFirewood"], steps.Select(static step => step.SchemaName));
        Assert.Equal(Constant.Of("tree7"), Assert.Single(steps[1].Arguments));
        Assert.Equal(Constant.Of("tree7"), Assert.Single(steps[2].Arguments));
        Assert.Equal(new Cost(7), totalCost);
        Assert.Equal(25, nodesExpanded);
    }

    private static SchemaSet CreateSchemas(params OperatorSchema[] schemas)
    {
        var result = SchemaSet.Create(schemas);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"Test schema set failed validation: {string.Join("; ", result.Error.Select(static e => e.Message))}");
    }
}