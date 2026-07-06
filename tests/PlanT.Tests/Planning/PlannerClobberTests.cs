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
/// Epic 04 Task 4: the clobber check (docs/designs/04-regressive-planner-design.md decision 4;
/// docs/designs/planner.md's "The Clobber Check"). Each domain here is minimal and purpose-built
/// to isolate one clobber scenario — deliberately separate from <see cref="FirewoodDomain"/>,
/// which has no interference and so cannot exercise pruning at all.
/// </summary>
public class PlannerClobberTests
{
    private static SchemaSet CreateSchemas(params OperatorSchema[] schemas)
    {
        var result = SchemaSet.Create(schemas);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"Test schema set failed validation: {string.Join("; ", result.Error.Select(static e => e.Message))}");
    }

    // Folds state.Apply across the returned plan from s0, checking each step's preconditions hold
    // immediately before it applies and that the plan's own goal holds once every step has —
    // the epic's "provably reaches a satisfying state" story as an executable check (the full
    // suite-wide harness is Task 7's; this is just enough to pin soundness for this file's tests).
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
    public void Plan_DeleteEffectClobbersProtectedCondition_PrunedInFavorOfSoundAlternative()
    {
        // B resolves directly against s0 first (its functor/arity bucket is smaller), so it is
        // PROTECTED by the time A is regressed. AchieveABad is cheaper but deletes B; the clobber
        // check must reject it, leaving AchieveAGood (which needs C, also in s0) as the only route.
        var achieveABad = new OperatorSchema(
            "AchieveABad", parameters: [], preconditions: [], addList: [new Fact("A")], deleteList: [new Fact("B")],
            cost: new StaticCost(new Cost(1)));
        var achieveAGood = new OperatorSchema(
            "AchieveAGood", parameters: [], preconditions: [new Fact("C")], addList: [new Fact("A")], deleteList: [],
            cost: new StaticCost(new Cost(5)));
        var schemas = CreateSchemas(achieveABad, achieveAGood);
        var initialState = State.From([new GroundFact("B"), new GroundFact("C")]);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var result = Planner.Plan(initialState, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var step = Assert.Single(plan.Steps);
        Assert.Equal("AchieveAGood", step.SchemaName);
        AssertPlanIsSound(initialState, plan);
    }

    [Fact]
    public void Plan_DeleteEffectClobbersStillOpenCondition_PrunedLeavesNoSoundPlan()
    {
        // A and B tie on candidate count, so A (first in the goal) is selected while B is still
        // OPEN, not yet protected. AchieveABad is the only schema adding A and it deletes B —
        // the clobber check must reject it even though B was never resolved yet, leaving no
        // route to A at all: the naive [AchieveABad, AchieveB] plan (which deletes B after
        // AchieveB has not yet run, per prepend ordering — the actual defect this check exists
        // for) must never be returned.
        var achieveABad = new OperatorSchema(
            "AchieveABad", parameters: [], preconditions: [], addList: [new Fact("A")], deleteList: [new Fact("B")],
            cost: new StaticCost(new Cost(1)));
        var achieveB = new OperatorSchema(
            "AchieveB", parameters: [], preconditions: [], addList: [new Fact("B")], deleteList: [],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(achieveABad, achieveB);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var result = Planner.Plan(State.Empty, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
    }

    [Fact]
    public void Plan_ConservativeCase_DeleteEffectMerelyUnifiableWithNeededCondition_IsStillPruned()
    {
        // AchieveDone(x)'s delete effect tag(x) has x completely unbound at regress time — no
        // precondition ever constrains it. The clobber probe unify(tag(x), tag(oak3), θ') always
        // succeeds (an unbound variable unifies with anything), even though a complete algorithm
        // tracking disequality could, in principle, leave x free to bind to something other than
        // oak3 and avoid the conflict. Design decision 4 / docs/designs/planner.md's "Clobber
        // Check" section: prune-on-unifiable is sound but conservative, and this pins that
        // documented conservatism as intended behavior rather than a bug to later "fix".
        var achieveDone = new OperatorSchema(
            "AchieveDone",
            parameters: [new Variable("x")],
            preconditions: [],
            addList: [new Fact("done")],
            deleteList: [new Fact("tag", new Variable("x"))],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(achieveDone);
        var initialState = State.From([new GroundFact("tag", Constant.Of("oak3"))]);
        var goal = Goal.Of(new Fact("done"), new Fact("tag", Constant.Of("oak3")));

        var result = Planner.Plan(initialState, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
    }

    [Fact]
    public void Plan_ClobberProbe_PrunedBranchBindingsDoNotLeakIntoTheSurvivingBranch()
    {
        // Two schemas each add a *ground* log fact for a different tree, standing in for two
        // candidate bindings of the same open (variable) condition log(?g). Unifying the open
        // condition against SchemaOak's add effect binds ?g ↦ oak3 as part of ITS OWN, entirely
        // separate substitution — but that branch is then pruned (its delete effect clobbers the
        // still-needed tag(oak3)). SchemaBirch's branch starts fresh from the parent node's θ
        // (Unifier.Unify never mutates its input), so if the returned plan's binding is birch7
        // with no trace of oak3 anywhere, the discarded oak3 probe demonstrably never touched it.
        var schemaOak = new OperatorSchema(
            "SchemaOak", parameters: [], preconditions: [],
            addList: [new Fact("log", Constant.Of("oak3"))], deleteList: [new Fact("tag", Constant.Of("oak3"))],
            cost: new StaticCost(new Cost(1)));
        var schemaBirch = new OperatorSchema(
            "SchemaBirch", parameters: [], preconditions: [],
            addList: [new Fact("log", Constant.Of("birch7"))], deleteList: [],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(schemaOak, schemaBirch);
        var initialState = State.From([new GroundFact("tag", Constant.Of("oak3"))]);
        var g = new Variable("g");
        var goal = Goal.Of(new Fact("log", g), new Fact("tag", Constant.Of("oak3")));

        var result = Planner.Plan(initialState, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var step = Assert.Single(plan.Steps);
        Assert.Equal("SchemaBirch", step.SchemaName);
        Assert.Contains(new GroundFact("log", Constant.Of("birch7")), step.AddList);
        Assert.DoesNotContain(plan.Steps, s => s.SchemaName == "SchemaOak");
        Assert.All(plan.Steps, s => Assert.DoesNotContain(s.AddList, f => f.Arguments.Contains(Constant.Of("oak3"))));
        AssertPlanIsSound(initialState, plan);
    }

    [Fact]
    public void Plan_NaivePlannerWouldReturnAClobberedPlan_ClobberCheckPreventsIt()
    {
        // The classic textbook shape: goal {A, B}; the only schema achieving A deletes B; B holds
        // in s0. Without the clobber check a planner would happily return [AchieveA] — sound only
        // by accident of never checking B afterward. With no alternative route to A in this
        // domain, the sole legal outcome is exhaustion; if a plan were returned instead, it would
        // have to be sound (checked here regardless, as the done criterion asks).
        var achieveA = new OperatorSchema(
            "AchieveA", parameters: [], preconditions: [], addList: [new Fact("A")], deleteList: [new Fact("B")],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(achieveA);
        var initialState = State.From([new GroundFact("B")]);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var result = Planner.Plan(initialState, schemas, goal, cancellationToken: TestContext.Current.CancellationToken);

        if (result.IsSuccess)
        {
            AssertPlanIsSound(initialState, result.Value.Plan);
        }
        else
        {
            Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        }
    }
}