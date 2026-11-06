using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

using PlanT.Goals;
using PlanT.Operators;
using PlanT.Planning;
using PlanT.States;
using PlanT.Terms;
using PlanT.Tests.Fixtures;
using PlanT.Unification;

using Xunit;

namespace PlanT.Tests.Planning;

/// <summary>
/// Epic 14 Task 4 (ADR-0008 / Design 14): the discharge rule that lets one regress move achieve
/// several open conditions at once. The lower half of this file probes
/// <see cref="Planner.RegressMove"/> directly, mirroring the Rust port's <c>regress_move</c> unit
/// tests exactly, so the discharge/fork/dedupe mechanics are pinned independent of condition
/// selection (Task 5's concern, untouched here). The upper half exercises the Spec Deltas
/// scenarios end to end through <see cref="Planner.Plan"/>.
/// </summary>
public class PlannerStepReuseTests
{
    // --- Spec Deltas scenarios, end to end ---

    [Fact]
    public void Plan_OneChopServesTwoGoalConditions_ReturnsTheThreeStepPlanAtCostSeven()
    {
        // Design Spec Deltas, "One chop serves two goal conditions": ChopLog(tree7) achieves both
        // log(?log) (which MakeFirewood needs) and the ground felled(tree7), so a regress that
        // discharges both makes the three-step plan reachable where the pre-Epic-14 planner
        // (discharging only the selected condition) returned SearchExhausted after 3 expansions.
        var goal = Goal.Of(new Fact("hasFirewood"), new Fact("felled", Constant.Of("tree7")));

        var result = Planner.Plan(
            WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        PlanAssertions.AssertPlanIsSound(WoodcutterDomain.InitialState, plan);

        Assert.Equal(["GetAxe", "ChopLog", "MakeFirewood"], plan.Steps.Select(static step => step.SchemaName));
        Assert.Equal(Constant.Of("tree7"), Assert.Single(plan.Steps[1].Arguments));
        Assert.Equal(Constant.Of("tree7"), Assert.Single(plan.Steps[2].Arguments));
        Assert.Equal(new Cost(7), plan.TotalCost);
        Assert.Equal(7, result.Value.Diagnostics.NodesExpanded);
    }

    // NOTE: order-independence of the returned plan (design Spec Deltas, "Condition selection does
    // not depend on goal order") is now pinned by PlannerSelectionTests
    // (Plan_ReversedWoodcutterGoal_ReturnsTheSamePlanCostAndNodeCount), which exercises the
    // reuse-aware selection rule Task 5 landed (ADR-0008 decision 3).

    [Fact]
    public void Plan_GroundGoalTwoConditionsSameChop_ReturnsTwoStepsAtCostSix()
    {
        var goal = Goal.Of(new Fact("log", Constant.Of("tree7")), new Fact("felled", Constant.Of("tree7")));

        var result = Planner.Plan(
            WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        PlanAssertions.AssertPlanIsSound(WoodcutterDomain.InitialState, plan);

        Assert.Equal(["GetAxe", "ChopLog"], plan.Steps.Select(static step => step.SchemaName));
        Assert.Equal(new Cost(6), plan.TotalCost);
    }

    [Fact]
    public void Plan_SingleTreeState_ReturnsThreeStepPlanAtCostSeven()
    {
        // The state, not the goal, forces the single instance: only mature(tree0) exists.
        var goal = Goal.Of(new Fact("hasFirewood"), new Fact("felled", Constant.Of("tree0")));

        var result = Planner.Plan(
            WoodcutterDomain.SingleTreeInitialState, WoodcutterDomain.Schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        PlanAssertions.AssertPlanIsSound(WoodcutterDomain.SingleTreeInitialState, plan);

        Assert.Equal(["GetAxe", "ChopLog", "MakeFirewood"], plan.Steps.Select(static step => step.SchemaName));
        Assert.Equal(Constant.Of("tree0"), Assert.Single(plan.Steps[1].Arguments));
        Assert.Equal(new Cost(7), plan.TotalCost);
    }

    [Fact]
    public void Plan_SharedPrecondition_ReturnsThreeStepPlanAtCostTenWithOneGetAxe()
    {
        // Design Spec Deltas, "A reused step is charged once": the two chops share the single
        // GetAxe that unlocks both, instead of each regressing its own copy (cost 12, two GetAxe
        // steps, under the pre-Epic-14 planner).
        var goal = Goal.Of(new Fact("felled", Constant.Of("tree1")), new Fact("felled", Constant.Of("tree2")));

        var result = Planner.Plan(
            WoodcutterDomain.InitialState, WoodcutterDomain.Schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        PlanAssertions.AssertPlanIsSound(WoodcutterDomain.InitialState, plan);

        Assert.Equal(3, plan.Steps.Length);
        Assert.Equal(new Cost(10), plan.TotalCost);
        Assert.Equal(1, plan.Steps.Count(static step => step.SchemaName == "GetAxe"));

        var chopped = plan.Steps
            .Where(static step => step.SchemaName == "ChopLog")
            .Select(static step => step.Arguments.Single())
            .OrderBy(static argument => argument.ToString(), StringComparer.Ordinal)
            .ToArray();
        Assert.Equal([Constant.Of("tree1"), Constant.Of("tree2")], chopped);
    }

    // Make(?y) with precondition ready(?y), adding p(?y) and q(?y). Design Spec Deltas, "A forced
    // binding does not destroy the only plan" — greedy (unconditional) discharge would force
    // ?y ↦ a from q(a) and lose the only route to p(?x); the fork keeps it.
    private static OperatorSchema MakeSchema() => new(
        "Make",
        parameters: [new Variable("y")],
        preconditions: [new Fact("ready", new Variable("y"))],
        addList: [new Fact("p", new Variable("y")), new Fact("q", new Variable("y"))],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    [Fact]
    public void Plan_AForcedBindingDoesNotDestroyTheOnlyPlan()
    {
        var state = State.From([new GroundFact("ready", Constant.Of("b")), new GroundFact("q", Constant.Of("a"))]);
        var schemas = PlanAssertions.CreateSchemas(MakeSchema());
        var goal = Goal.Of(new Fact("p", new Variable("x")), new Fact("q", Constant.Of("a")));

        var result = Planner.Plan(state, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var step = Assert.Single(plan.Steps);
        Assert.Equal("Make", step.SchemaName);
        Assert.Equal(Constant.Of("b"), Assert.Single(step.Arguments));
    }

    // Refresh(?x) has no preconditions, adds p(?x) and q(?x), and deletes p(?x) — within one
    // action the add wins (result = (state − deletes) ∪ adds), so the clobber check must not
    // probe deletes against a condition this same instance discharges. Design Spec Deltas, "An
    // instance that re-adds what it deletes is not pruned".
    private static OperatorSchema RefreshSchema() => new(
        "Refresh",
        parameters: [new Variable("x")],
        preconditions: [],
        addList: [new Fact("p", new Variable("x")), new Fact("q", new Variable("x"))],
        deleteList: [new Fact("p", new Variable("x"))],
        cost: new StaticCost(new Cost(1)));

    [Fact]
    public void Plan_AnInstanceThatReAddsWhatItDeletesIsNotPruned()
    {
        var schemas = PlanAssertions.CreateSchemas(RefreshSchema());
        var goal = Goal.Of(new Fact("q", Constant.Of("a")), new Fact("p", Constant.Of("a")));

        var result = Planner.Plan(State.Empty, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var step = Assert.Single(plan.Steps);
        Assert.Equal("Refresh", step.SchemaName);
        Assert.Equal(Constant.Of("a"), Assert.Single(step.Arguments));
        Assert.Equal(new Cost(1), plan.TotalCost);
    }

    // --- discharge mechanics: direct Planner.RegressMove probes ---

    // Drains every child Planner.RegressMove reports through `consider`, mirroring the Rust
    // port's run_regress_move harness: these tests care only about which children a regress move
    // produces, not about queue/diagnostics bookkeeping.
    private static List<SearchNode> RunRegressMove(
        SearchNode node,
        Fact condition,
        ImmutableList<Fact> openWithoutCondition,
        State initialState,
        SchemaSet schemas,
        PlannerOptions? options = null)
    {
        var children = new List<SearchNode>();
        Planner.RegressMove(
            node,
            condition,
            openWithoutCondition,
            initialState,
            schemas,
            options ?? new PlannerOptions(),
            reportPlanLengthBoundPruned: static () => { },
            children.Add);
        return children;
    }


    private static SearchNode NodeWithOpen(params Fact[] open) => new(
        Open: ImmutableList.CreateRange(open),
        Protected: ImmutableList<Fact>.Empty,
        Theta: Substitution.Empty,
        Plan: ImmutableList<OperatorSchema>.Empty,
        Nogoods: ImmutableList<Nogood>.Empty,
        G: 0,
        Sequence: 0);

    [Fact]
    public void RegressMove_FreeDischarge_ForksIntoADischargedChildPushedBeforeTheKeptChild()
    {
        // Selected condition q(a) regressed through Make(?y) (no deletes) binds ?y ↦ a; the
        // remaining open condition p(a) then unifies with Make's own p(?y) effect under that SAME
        // binding — no new binding, so it is a free discharge. Design D1: every match forks, free
        // ones included, because the kept p(a) is still a binding site for a later instance (the
        // F1 shape). Two children: [ready(?y)] (discharged) pushed first, then [p(a), ready(?y)]
        // (kept) — design D3 push order.
        var schemas = PlanAssertions.CreateSchemas(MakeSchema());
        var condition = new Fact("q", Constant.Of("a"));
        var openWithoutCondition = ImmutableList.Create(new Fact("p", Constant.Of("a")));
        var node = NodeWithOpen(condition, openWithoutCondition[0]);

        var children = RunRegressMove(node, condition, openWithoutCondition, State.Empty, schemas);

        Assert.Equal(2, children.Count);
        Assert.Single(children[0].Open);
        Assert.Equal("ready", children[0].Open[0].Functor);
        Assert.Equal(2, children[1].Open.Count);
        Assert.Contains(children[1].Open, f => f.Functor == "p");
    }

    [Fact]
    public void RegressMove_BindingIntroducingDischarge_KeepsAReachableNotDischargedBranch()
    {
        // Selected condition q(a) regressed through Make(?y) binds ?y ↦ a; the remaining open
        // condition p(?x) then unifies with Make's p(?y) effect (i.e. p(a)) under that binding,
        // but only by ALSO binding ?x ↦ a — a new binding, so this must fork: one child discharges
        // p(?x) (open drops to just the precondition), one leaves it open (open keeps p(?x)
        // alongside the precondition).
        var schemas = PlanAssertions.CreateSchemas(MakeSchema());
        var condition = new Fact("q", Constant.Of("a"));
        var openWithoutCondition = ImmutableList.Create(new Fact("p", new Variable("x")));
        var node = NodeWithOpen(new Fact("p", new Variable("x")), condition);

        var children = RunRegressMove(node, condition, openWithoutCondition, State.Empty, schemas);

        Assert.Equal(2, children.Count);

        var discharged = Assert.Single(children, child => !child.Open.Any(f => f.Functor == "p"));
        Assert.Single(discharged.Open);
        Assert.Equal("ready", discharged.Open[0].Functor);

        var notDischarged = Assert.Single(children, child => child.Open.Any(f => f.Functor == "p"));
        Assert.Equal(2, notDischarged.Open.Count);
        Assert.Contains(notDischarged.Open, f => f.Functor == "p" && f.Arguments.Length == 1);
        Assert.Contains(notDischarged.Open, f => f.Functor == "ready" && f.Arguments.Length == 1);
    }

    // Act(?y) — no preconditions, add = [selectedFact, p(a), p(?y)], delete = [d(?y)] — is
    // ADR-0008 decision 1's amended counterexample against stopping at the first free match: p(a)
    // is a free match for a remaining p(a) condition (no new binding), but p(?y) is a
    // binding-introducing match for the SAME condition. Under the complete clobber check
    // (ADR-0009), a delete effect that is merely unifiable with a needed condition no longer
    // prunes the branch outright — it survives under a Nogood instead — so BOTH forks now
    // survive: discharging p(a) for free leaves ?y unbound, and the probe unify(d(?y), d(c))
    // merely unifies (no new binding forces it), so that branch is constrained by
    // Nogood(d(?y), d(c)) rather than pruned; the binding-introducing p(?y) match (binding
    // ?y ↦ a) makes d(?y) walk to d(a), which does not unify with the needed d(c) at all, so that
    // branch is clobber-free forever.
    private static OperatorSchema ActSchema() => new(
        "Act",
        parameters: [new Variable("y")],
        preconditions: [],
        addList: [new Fact("selectedFact"), new Fact("p", Constant.Of("a")), new Fact("p", new Variable("y"))],
        deleteList: [new Fact("d", new Variable("y"))],
        cost: new StaticCost(new Cost(1)));

    [Fact]
    public void RegressMove_BindingIntroducingMatchSurvivesEvenWhenAFreeMatchExistsForTheSameCondition()
    {
        var schemas = PlanAssertions.CreateSchemas(ActSchema());
        var condition = new Fact("selectedFact");
        var openWithoutCondition = ImmutableList.Create(
            new Fact("p", Constant.Of("a")),
            new Fact("d", Constant.Of("c")));
        var node = NodeWithOpen(condition, openWithoutCondition[0], openWithoutCondition[1]);

        var children = RunRegressMove(node, condition, openWithoutCondition, State.Empty, schemas);

        // Three surviving children in push order (design D3): the free discharge (constrained by
        // a Nogood), the binding-introducing discharge (permanently clobber-free), then the
        // not-discharged branch (which keeps p(a) open and is constrained by a Nogood too).
        Assert.Equal(3, children.Count);

        // Every child keeps d(c) open — the clobber check no longer removes the free branch from
        // the frontier, it constrains it. Only the last keeps p(a).
        Assert.All(children, child => Assert.Contains(child.Open, f => f.Functor == "d"));
        Assert.DoesNotContain(children[0].Open, f => f.Functor == "p");
        Assert.DoesNotContain(children[1].Open, f => f.Functor == "p");
        Assert.Contains(children[2].Open, f => f.Functor == "p");

        // The free branch and the kept branch leave ?y unbound, so d(?y) vs d(c) remains merely
        // unifiable and each carries a pending nogood; the binding branch's ?y ↦ a already rules
        // out ever colliding, so it carries none.
        Assert.Equal([1, 0, 1], children.Select(child => child.Nogoods.Count).ToArray());
    }

    // ActTwoBinders(?y, ?z) — add = [selectedFact, p(?y), p(?z)] — a condition matching two
    // different-variable effects, neither free, forks once per effect plus the not-discharged
    // branch.
    private static OperatorSchema ActTwoBindersSchema() => new(
        "ActTwoBinders",
        parameters: [new Variable("y"), new Variable("z")],
        preconditions: [],
        addList: [new Fact("selectedFact"), new Fact("p", new Variable("y")), new Fact("p", new Variable("z"))],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    [Fact]
    public void RegressMove_ConditionMatchingTwoBindingEffects_ForksOncePerEffectPlusNotDischargedBranch()
    {
        var schemas = PlanAssertions.CreateSchemas(ActTwoBindersSchema());
        var condition = new Fact("selectedFact");
        var openWithoutCondition = ImmutableList.Create(new Fact("p", Constant.Of("a")));
        var node = NodeWithOpen(condition, openWithoutCondition[0]);

        var children = RunRegressMove(node, condition, openWithoutCondition, State.Empty, schemas);

        Assert.Equal(3, children.Count);
        Assert.Equal(2, children.Count(child => !child.Open.Any(f => f.Functor == "p")));
        Assert.Equal(1, children.Count(child => child.Open.Any(f => f.Functor == "p")));
    }

    // DupProbe(?y) — add = [sel, p(a), p(?y)], no deletes — demonstrates that two DIFFERENT add
    // effects can still produce the SAME resulting substitution: once an earlier discharge has
    // bound ?y ↦ a, p(a) and p(?y) are the same fact, so unifying either against a later p(?x)
    // condition yields an identical θ. Two forks holding the same (theta, discharged) pair are
    // one alternative counted twice, not two, and must collapse.
    private static OperatorSchema DupProbeSchema() => new(
        "DupProbe",
        parameters: [new Variable("y")],
        preconditions: [],
        addList: [new Fact("sel"), new Fact("p", Constant.Of("a")), new Fact("p", new Variable("y"))],
        deleteList: [],
        cost: new StaticCost(new Cost(1)));

    [Fact]
    public void RegressMove_DuplicateBranchesFromDifferentEffectsProducingTheSameSubstitution_Collapse()
    {
        var schemas = PlanAssertions.CreateSchemas(DupProbeSchema());
        var condition = new Fact("sel");
        var openWithoutCondition = ImmutableList.Create(
            new Fact("p", Constant.Of("a")),
            new Fact("p", new Variable("x")));
        var node = NodeWithOpen(condition, openWithoutCondition[0], openWithoutCondition[1]);

        var children = RunRegressMove(node, condition, openWithoutCondition, State.Empty, schemas);

        // Without the dedupe, the branch that already bound ?y ↦ a (from discharging p(a) for
        // free) would fork identically through both p(a) and p(?y) against the remaining p(?x)
        // condition, producing one more child, structurally identical to another. With the dedupe
        // that pair collapses to one. Per p(a) branch (free, binding, kept) the p(?x) walk gives
        // 3 (free), 2 (binding, collapsed) and 3 (kept) children: 8 in total (design D1).
        Assert.Equal(8, children.Count);

        for (var i = 0; i < children.Count; i++)
        {
            for (var j = i + 1; j < children.Count; j++)
            {
                var duplicate = children[i].Open.SequenceEqual(children[j].Open) && children[i].Theta.Equals(children[j].Theta);
                Assert.False(duplicate, $"children[{i}] and children[{j}] are duplicate branches");
            }
        }
    }

    // --- F1 and F2 (planner-completeness-audit-followups, design D1 and D2) ---

    private static IEnumerable<PlannerOptions> BothSelectionModes()
    {
        yield return new PlannerOptions();
        yield return new PlannerOptions { BranchOverTiedConditions = true };
    }

    private static string StepText(PlanT.Plans.PlanStep step) =>
        step.Arguments.Length == 0
            ? step.SchemaName
            : $"{step.SchemaName}({string.Join(",", step.Arguments)})";

    private static OperatorSchema Schema(
        string name, string[] parameters, Fact[] pre, Fact[] add, Fact[] del) => new(
        name,
        parameters: [.. parameters.Select(static p => new Variable(p))],
        preconditions: pre,
        addList: add,
        deleteList: del,
        cost: new StaticCost(new Cost(1)));

    [Fact]
    public void Plan_AFreeDischargeKeepsTheBranchThatGroundsThePlan()
    {
        // F1: Mk (pre k) adds g and h(a); Sx(?x) adds h(?x) and k; goal [g, h(a)]. Regressing Mk
        // for g freely discharges h(a). Only the kept branch lets Sx(?x) regress for h(a) and bind
        // ?x ↦ a; the relaxed branch reaches Sx(?x) for k alone and ends unground.
        var schemas = PlanAssertions.CreateSchemas(
            Schema("Mk", [], [new Fact("k")], [new Fact("g"), new Fact("h", Constant.Of("a"))], []),
            Schema("Sx", ["x"], [], [new Fact("h", new Variable("x")), new Fact("k")], []));
        var goal = Goal.Of(new Fact("g"), new Fact("h", Constant.Of("a")));

        foreach (var options in BothSelectionModes())
        {
            var result = Planner.Plan(
                State.Empty, schemas, goal, options, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            var plan = result.Value.Plan;
            Assert.Equal(["Sx(a)", "Mk"], plan.Steps.Select(StepText));
            Assert.Equal(new Cost(2), plan.TotalCost);
            PlanAssertions.AssertPlanIsSound(State.Empty, plan);
        }
    }

    private static SchemaSet RefreshDomain(OperatorSchema refresh) => PlanAssertions.CreateSchemas(
        refresh,
        Schema("Op1", [], [new Fact("q")], [new Fact("s")], []),
        Schema("Dec1", [], [new Fact("never")], [new Fact("s")], []),
        Schema("Dec2", [], [new Fact("never")], [new Fact("s")], []));

    [Fact]
    public void Plan_AStepThatReAddsAProtectedGroundConditionIsNotPruned()
    {
        // F2 ground: state {p(a), fuel}; Refresh (pre fuel) adds p(a), q and deletes p(a), fuel;
        // goal [p(a), s]. p(a) resolves against the state and is protected; Refresh then re-adds
        // it, so the add wins and the delete must not prune.
        var state = State.From([new GroundFact("p", Constant.Of("a")), new GroundFact("fuel")]);
        var schemas = RefreshDomain(Schema(
            "Refresh",
            [],
            [new Fact("fuel")],
            [new Fact("p", Constant.Of("a")), new Fact("q")],
            [new Fact("p", Constant.Of("a")), new Fact("fuel")]));
        var goal = Goal.Of(new Fact("p", Constant.Of("a")), new Fact("s"));

        foreach (var options in BothSelectionModes())
        {
            var result = Planner.Plan(state, schemas, goal, options, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            var plan = result.Value.Plan;
            Assert.Equal(["Refresh", "Op1"], plan.Steps.Select(StepText));
            Assert.Equal(new Cost(2), plan.TotalCost);
            PlanAssertions.AssertPlanIsSound(state, plan);
        }
    }

    [Fact]
    public void Plan_AStepThatReAddsAProtectedConditionThroughABindingIsNotPruned()
    {
        // F2 binding: Refresh2(?y) (pre fuel, r(?y)) adds p(?y), q and deletes p(a), fuel; the
        // state also holds r(a). At probe time p(?y) only unifies with the protected p(a); the
        // discharging branch binds ?y ↦ a and drops p(a) from Protected.
        var state = State.From([
            new GroundFact("p", Constant.Of("a")),
            new GroundFact("r", Constant.Of("a")),
            new GroundFact("fuel"),
        ]);
        var schemas = RefreshDomain(Schema(
            "Refresh2",
            ["y"],
            [new Fact("fuel"), new Fact("r", new Variable("y"))],
            [new Fact("p", new Variable("y")), new Fact("q")],
            [new Fact("p", Constant.Of("a")), new Fact("fuel")]));
        var goal = Goal.Of(new Fact("p", Constant.Of("a")), new Fact("s"));

        foreach (var options in BothSelectionModes())
        {
            var result = Planner.Plan(state, schemas, goal, options, TestContext.Current.CancellationToken);

            Assert.True(result.IsSuccess);
            var plan = result.Value.Plan;
            Assert.Equal(["Refresh2(a)", "Op1"], plan.Steps.Select(StepText));
            Assert.Equal(new Cost(2), plan.TotalCost);
            PlanAssertions.AssertPlanIsSound(state, plan);
        }
    }

    [Fact]
    public void RegressMove_TheProtectedWalkFollowsTheOpenWalkInPushOrder()
    {
        // Open [q, o(a)], protected [p(a)], selected q. Design D3: the walk visits o(a) then p(a),
        // and per condition pushes the discharge before the kept branch, so the depth-first
        // product is (open, protected) = discharge/discharge, discharge/kept, kept/discharge,
        // kept/kept. Were the protected condition walked first the middle two would swap.
        var schemas = PlanAssertions.CreateSchemas(Schema(
            "AddsAll",
            [],
            [],
            [new Fact("q"), new Fact("o", Constant.Of("a")), new Fact("p", Constant.Of("a"))],
            []));
        var condition = new Fact("q");
        var openWithoutCondition = ImmutableList.Create(new Fact("o", Constant.Of("a")));
        var node = NodeWithOpen(condition, openWithoutCondition[0]) with
        {
            Protected = ImmutableList.Create(new Fact("p", Constant.Of("a"))),
        };

        var children = RunRegressMove(node, condition, openWithoutCondition, State.Empty, schemas);

        Assert.Equal(
            [(0, 0), (0, 1), (1, 0), (1, 1)],
            children.Select(static child => (child.Open.Count, child.Protected.Count)));
    }
}