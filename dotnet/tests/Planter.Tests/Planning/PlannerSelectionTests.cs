using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.Plans;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;

using Xunit;

namespace Planter.Tests.Planning;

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
            WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, forwardGoal, TestOptions.Backward, TestContext.Current.CancellationToken);
        var reversed = Planner.Plan(
            WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, reversedGoal, TestOptions.Backward, TestContext.Current.CancellationToken);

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
        var options = TestOptions.Backward with { MaxIterations = 0 };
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

    private static SchemaSet TwoRegressionsDeepSchemas() => PlanAssertions.CreateSchemas(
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
        // mature(tree0) before log(?log) is ever reached. Under the complete clobber check
        // (ADR-0009), the branch that regresses ChopLog again for the plank chain is no longer
        // pruned outright by the merely-unifiable mature(?tree) vs the protected mature(tree0) —
        // it survives under a Nogood and is only eliminated once ?tree is forced to tree0, which
        // costs extra node expansions before the search exhausts (selection commitment, not the
        // clobber check, is what still loses this plan: see PlanningFailureKind.SearchExhausted's
        // documentation). The design's "What the spike measured" table pins the figure that
        // discriminates this rule from positional tie-breaking: 6 nodes under step-reuse-only
        // (positional tie-breaking, not tested by this file) and 10 under step-reuse plus the
        // default (consumer-first) selection rule, now that the complete check lets more branches
        // survive to be counted.
        var schemas = TwoRegressionsDeepSchemas();
        var goal = TwoRegressionsDeepGoal();

        // The rule orders the first pass. Later passes find the plan whatever it chose (ADR-0020).
        var result = Planner.Plan(
            WoodcutterDomain.SingleTreeInitialState,
            schemas,
            goal,
            TestOptions.Backward with { Strategy = PlanningStrategy.Backward with { MaxSelectionRevisits = 0 } },
            TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        Assert.Equal(10, result.Error.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_TheOptionRecoversThePlanTheDefaultRuleMisses()
    {
        var schemas = TwoRegressionsDeepSchemas();
        var goal = TwoRegressionsDeepGoal();
        var options = TestOptions.Backward with
        {
            Strategy = PlanningStrategy.Backward with { BranchOverTiedConditions = true },
        };

        var result = Planner.Plan(
            WoodcutterDomain.SingleTreeInitialState, schemas, goal, options, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;

        Assert.Equal(["GetAxe", "ChopLog", "MakePlank", "MakeFirewood"], plan.Steps.Select(static step => step.SchemaName));
        Assert.Equal(Constant.Of("tree0"), Assert.Single(plan.Steps[1].Arguments));
        Assert.Equal(Constant.Of("tree0"), Assert.Single(plan.Steps[2].Arguments));
        Assert.Equal(new Cost(8), plan.TotalCost);
    }

    // --- the fuzz-found boundary: selection loses a plan every goal order used to reach
    // (ADR-0008 decision 3's stated limit, measured post-Epic-14 by ~62,000-domain differential
    // fuzzing at a loss rate of 3/17,362 domains, ~0.02%) ---

    private static readonly Variable FuzzX0 = new("x0");
    private static readonly Variable FuzzG0 = new("g0");

    private static OperatorSchema FuzzS0Schema() => new(
        "S0",
        parameters: [FuzzX0],
        preconditions: [],
        addList: [new Fact("r", FuzzX0), new Fact("r"), new Fact("t", FuzzX0)],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    private static OperatorSchema FuzzS1Schema() => new(
        "S1",
        parameters: [FuzzX0],
        preconditions: [new Fact("r", FuzzX0)],
        addList: [new Fact("p", FuzzX0), new Fact("q", Constant.Of("a"))],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    private static OperatorSchema FuzzS2Schema() => new(
        "S2",
        parameters: [],
        preconditions: [new Fact("t", Constant.Of("b")), new Fact("q", Constant.Of("b"))],
        addList: [new Fact("r"), new Fact("r", Constant.Of("a"))],
        deleteList: [new Fact("t")],
        cost: new StaticCost(new Cost(1)));

    private static OperatorSchema FuzzS3Schema() => new(
        "S3",
        parameters: [],
        preconditions: [],
        addList: [new Fact("p"), new Fact("q", Constant.Of("b"))],
        deleteList: [new Fact("t", Constant.Of("c"))],
        cost: new StaticCost(new Cost(1)));

    private static OperatorSchema FuzzS4Schema() => new(
        "S4",
        parameters: [],
        preconditions: [new Fact("t", Constant.Of("a"))],
        addList: [new Fact("p"), new Fact("t", Constant.Of("a"))],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    private static SchemaSet FuzzBoundarySchemas() => PlanAssertions.CreateSchemas(
        FuzzS0Schema(), FuzzS1Schema(), FuzzS2Schema(), FuzzS3Schema(), FuzzS4Schema());

    private static State FuzzBoundaryState() => State.From([new GroundFact("q")]);

    private static Goal FuzzBoundaryGoal() =>
        Goal.Of(new Fact("r"), new Fact("q"), new Fact("t", FuzzG0));

    [Fact]
    public void Plan_TheDefaultRuleLosesAPlanEveryPreEpicGoalOrderFound()
    {
        // Mirrors corpus/Domains/selection-loses-order-independent-plan.json (see that file's
        // description for the full mechanism, corrected under ADR-0009). S0(?x0) has no
        // preconditions and an unconstrained parameter, so it can discharge both open conditions r
        // and t(?g0) at once through a purely self-referential unification (?x0 aliased to the
        // equally free ?g0, never to a ground constant), and the default rule's deterministic
        // selection commits to exactly that discharge first. Before this epic that unground
        // candidate was the ONLY solution node the search reached before exhausting: S3 deletes
        // t(c), which unifies with the still-open t(?g0), and the conservative clobber check
        // pruned the branch that would have grounded the plan. Under the complete check that
        // branch survives instead, constrained by Nogood(t(c), t(?g0)), and the resolve that later
        // binds ?g0 ↦ b settles it (t(c) vs t(b) no longer unify) rather than violating it — so the
        // search finds the groundable plan S0(b), S3, S2 at cost 3 before it would have exhausted.
        // MaxPlanLength is still load-bearing, not incidental: without it, S0's unconstrained
        // parameter lets the search spawn an unbounded stream of structurally-fresh instances and
        // never empties its frontier (measured pre-epic: IterationLimitReached, not exhausted,
        // from 2,000 through 50,000 iterations). Bounding plan length at 6 still keeps that
        // unbounded branch in check.
        var schemas = FuzzBoundarySchemas();
        var goal = FuzzBoundaryGoal();
        var options = TestOptions.Backward with { MaxPlanLength = 6 };

        var result = Planner.Plan(
            FuzzBoundaryState(), schemas, goal, options, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;

        Assert.Equal(["S0", "S3", "S2"], plan.Steps.Select(static step => step.SchemaName));
        Assert.Equal(Constant.Of("b"), Assert.Single(plan.Steps[0].Arguments));
        Assert.Equal(new Cost(3), plan.TotalCost);
        Assert.Equal(11, result.Value.Diagnostics.NodesExpanded);
    }

    [Fact]
    public void Plan_TheOptionRecoversAPlanCheaperThanAnyPreEpicGoalOrderFound()
    {
        // Mirrors corpus/Domains/selection-loses-order-independent-plan-branching.json.
        // BranchOverTiedConditions expands every tied-best condition instead of committing to the
        // default rule's single choice, so the branch that regresses t(?g0) through S4's ground
        // add t(a) — binding ?g0 = a and letting a single S0(a) discharge both r and the now-ground
        // t(a) for free — is explored too, and is found first: S0(a), S4 at cost 2. That plan is
        // cheaper than the pre-epic (positional-tie-break) planner ever found for this domain
        // across any of the six goal-order permutations, because the pre-epic planner never
        // discharged r and t(?g0) through the same instance at all.
        var schemas = FuzzBoundarySchemas();
        var goal = FuzzBoundaryGoal();
        var options = TestOptions.Backward with
        {
            MaxPlanLength = 6,
            Strategy = PlanningStrategy.Backward with { BranchOverTiedConditions = true },
        };

        var result = Planner.Plan(
            FuzzBoundaryState(), schemas, goal, options, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;

        Assert.Equal(["S0", "S4"], plan.Steps.Select(static step => step.SchemaName));
        Assert.Equal(Constant.Of("a"), Assert.Single(plan.Steps[0].Arguments));
        Assert.Equal(new Cost(2), plan.TotalCost);
        Assert.Equal(10, result.Value.Diagnostics.NodesExpanded);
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

    private static SchemaSet ZedAlphaSchemas() => PlanAssertions.CreateSchemas(MakeZedSchema(), MakeAlphaSchema());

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
            var result = Planner.Plan(state, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess, $"expected a plan for {string.Join(", ", goalConditions.Select(static f => f.Functor))}");
            var plan = result.Value.Plan;

            Assert.Equal(["MakeAlpha", "MakeZed"], plan.Steps.Select(static step => step.SchemaName));
            Assert.Equal(new Cost(2), plan.TotalCost);
        }
    }

    [Fact]
    public void Plan_WoodcutterThreeConditionGoalIsOrderIndependentAcrossAllSixPermutationsWithBranching()
    {
        // A genuine three-way tie at the root (hasFirewood, felled(tree7), and hasAxe all tie at
        // one candidate) gives felled and hasFirewood an EQUAL consumer score (each picks up
        // credit from hasAxe being a third tied condition) and an equal destroy score, so the
        // canonical fallback commits to felled first for every order, which forces a second,
        // independent ChopLog instance for hasFirewood's log/1 need. Under ADR-0009's complete
        // clobber check that second instance's delete effect no longer prunes the branch outright
        // — it survives under a Nogood instead — so the default rule ALSO now succeeds in every
        // order (design "Cases handed over by Epic 14": cost 13, 10 nodes, in all six orders),
        // where it used to exhaust in all six. BranchOverTiedConditions still finds the cheaper
        // cost-7 plan this test pins, because it explores the whole three-way tie at the root
        // instead of committing to felled first — the design corrects the Heuristic and Ordering
        // paragraph to state exactly this: default options give cost 13 in all six orders, and
        // branching gives cost 7. This test exercises the OPTION, to pin the cheaper,
        // order-independent plan branching finds; it says nothing against the default rule also
        // succeeding here now.
        var options = TestOptions.Backward with
        {
            Strategy = PlanningStrategy.Backward with { BranchOverTiedConditions = true },
        };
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

}