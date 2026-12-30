using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.Plans;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;
using Planter.Tests.Planning;

using Xunit;

namespace Planter.Tests.Plans;

/// <summary>
/// Epic 05 Task 2: <see cref="Plan.Validate(State)"/> and <see cref="PlanValidity"/>'s validated
/// construction, proven against the firewood plan and small purpose-built drift scenarios.
/// </summary>
public class PlanValidateTests
{
    // Same construction as the Epic 04 planner tests and PlanSimulateTests: with no candidate
    // ordering the planner tries the mature/1 facts in the canonical condition order and chops
    // birch7, so the firewood plan used here supplies an ordering that commits to oak3, the
    // worked trace's tree.
    private static readonly IComparer<GroundFact> PreferOak3 =
        Comparer<GroundFact>.Create((a, b) => string.CompareOrdinal(b.ToString(), a.ToString()));

    private static Plan PlanFirewood(State initialState, Goal goal)
    {
        var result = Planner.Plan(
            initialState, FirewoodDomain.Schemas, goal, new PlannerOptions { Strategy = PlanningStrategy.Backward with { CandidateOrdering = PreferOak3 } });

        Assert.True(result.IsSuccess);
        return result.Value.Plan;
    }

    [Fact]
    public void Validate_AgainstTheOriginalState_IsValidWithNoFailureDetail()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));
        var plan = PlanFirewood(FirewoodDomain.InitialState, goal);

        var validity = plan.Validate(FirewoodDomain.InitialState);

        Assert.True(validity.IsValid);
        Assert.Null(validity.Kind);
        Assert.Null(validity.FirstFailingStepIndex);
        Assert.Empty(validity.MissingConditions);
        PlanAssertions.AssertValidateAgreesWithSimulate(FirewoodDomain.InitialState, plan);
    }

    [Fact]
    public void Validate_DestroyedMidPlanPrecondition_NamesTheStepAndTheMissingCondition()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));
        var plan = PlanFirewood(FirewoodDomain.InitialState, goal);
        var brokenState = FirewoodDomain.InitialState.Remove(FirewoodDomain.MatureOak);

        var validity = plan.Validate(brokenState);

        Assert.False(validity.IsValid);
        Assert.Equal(PlanInvalidityKind.PreconditionsNotMet, validity.Kind);
        Assert.Equal(1, validity.FirstFailingStepIndex);
        Assert.Equal([FirewoodDomain.MatureOak], validity.MissingConditions);
        PlanAssertions.AssertValidateAgreesWithSimulate(brokenState, plan);
    }

    [Fact]
    public void Validate_GoalProtectedConditionDrifted_AllStepsExecutable_ReportsGoalNotSatisfied()
    {
        // "dayIsSunny" is a bystander fact: present in s0, named in the goal, but touched by no
        // schema's precondition/add/delete list at all. That is deliberate — a goal condition
        // sharing a predicate with a schema's delete list (e.g. mature/1, which ChopLog deletes
        // generically as mature(?tree)) would entangle the returned plan's shape with the clobber
        // check's constraint machinery (ADR-0009): the regress branch would survive under a
        // Nogood rather than being rejected outright, but which tree the search settles on, and
        // therefore which plan Validate is exercised against, would then depend on that
        // machinery too. A condition wholly unrelated to every schema is what isolates "the goal
        // itself drifted" from "the clobber check shaped this plan".
        var initialState = FirewoodDomain.InitialState.Add(new GroundFact("dayIsSunny"));
        var goal = Goal.Of(new Fact("hasFirewood"), new Fact("dayIsSunny"));
        var plan = PlanFirewood(initialState, goal);

        // The sun set: every step's own precondition (axeAvailable, mature(oak3), hasAxe,
        // log(oak3)) is still present, so all three steps still execute cleanly — only the
        // goal-protected condition is gone from the final state.
        var driftedState = initialState.Remove(new GroundFact("dayIsSunny"));

        var validity = plan.Validate(driftedState);

        Assert.False(validity.IsValid);
        Assert.Equal(PlanInvalidityKind.GoalNotSatisfied, validity.Kind);
        Assert.Null(validity.FirstFailingStepIndex);
        Assert.Equal([new Fact("dayIsSunny")], validity.MissingConditions);
        PlanAssertions.AssertValidateAgreesWithSimulate(driftedState, plan);

        // Confirm the premise directly: simulation itself must succeed (every step executable).
        Assert.True(plan.Simulate(driftedState).IsSuccess);
    }

    [Fact]
    public void Validate_GoalWithSharedVariableAcrossConditions_ConjunctionFails_ReportsEveryCondition()
    {
        // mature(x) individually matches (x -> oak3) and felled(x) individually matches
        // (x -> birch7), but no single x satisfies both at once — the conjunction Goal.Of
        // requires. No single condition is "the" culprit here, so every goal condition is
        // reported (the documented fallback in Plan.Validate for the shared-variable case).
        var x = new Variable("x");
        var state = State.From(
            [new GroundFact("mature", Constant.Of("oak3")), new GroundFact("felled", Constant.Of("birch7"))]);
        var goal = Goal.Of(new Fact("mature", x), new Fact("felled", x));
        var plan = new Plan([], goal, new Cost(0));

        var validity = plan.Validate(state);

        Assert.False(validity.IsValid);
        Assert.Equal(PlanInvalidityKind.GoalNotSatisfied, validity.Kind);
        Assert.Null(validity.FirstFailingStepIndex);
        Assert.Equal<Fact>(goal.Conditions, validity.MissingConditions);
        PlanAssertions.AssertValidateAgreesWithSimulate(state, plan);
    }

    [Fact]
    public void Validate_EmptyPlan_ValidIfAndOnlyIfGoalIsSatisfied()
    {
        var goal = Goal.Of(FirewoodDomain.AxeAvailable);
        var emptyPlan = new Plan([], goal, new Cost(0));

        var whenSatisfied = emptyPlan.Validate(FirewoodDomain.InitialState);
        Assert.True(whenSatisfied.IsValid);
        PlanAssertions.AssertValidateAgreesWithSimulate(FirewoodDomain.InitialState, emptyPlan);

        var withoutAxe = FirewoodDomain.InitialState.Remove(FirewoodDomain.AxeAvailable);
        var whenNotSatisfied = emptyPlan.Validate(withoutAxe);
        Assert.False(whenNotSatisfied.IsValid);
        Assert.Equal(PlanInvalidityKind.GoalNotSatisfied, whenNotSatisfied.Kind);
        Assert.Null(whenNotSatisfied.FirstFailingStepIndex);
        Assert.Equal([FirewoodDomain.AxeAvailable], whenNotSatisfied.MissingConditions);
        PlanAssertions.AssertValidateAgreesWithSimulate(withoutAxe, emptyPlan);
    }

    [Fact]
    public void Validate_NullState_ThrowsArgumentNullException()
    {
        var goal = Goal.Of(new Fact("hasFirewood"));
        var plan = PlanFirewood(FirewoodDomain.InitialState, goal);

        Assert.Throws<ArgumentNullException>(() => plan.Validate(null!));
    }

    [Fact]
    public void PlanValidity_Valid_HasNoFailureDetail()
    {
        var validity = PlanValidity.Valid();

        Assert.True(validity.IsValid);
        Assert.Null(validity.Kind);
        Assert.Null(validity.FirstFailingStepIndex);
        Assert.Empty(validity.MissingConditions);
    }

    [Fact]
    public void PlanValidity_Invalid_PreconditionsNotMetWithoutStepIndex_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(
            () => PlanValidity.Invalid(PlanInvalidityKind.PreconditionsNotMet, null, [new Fact("x")]));
    }

    [Fact]
    public void PlanValidity_Invalid_GoalNotSatisfiedWithStepIndex_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(
            () => PlanValidity.Invalid(PlanInvalidityKind.GoalNotSatisfied, 0, [new Fact("x")]));
    }

    [Fact]
    public void PlanValidity_Invalid_NoMissingConditions_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(
            () => PlanValidity.Invalid(PlanInvalidityKind.PreconditionsNotMet, 0, []));
    }

    [Fact]
    public void PlanValidity_Invalid_NullMissingConditions_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => PlanValidity.Invalid(PlanInvalidityKind.PreconditionsNotMet, 0, null!));
    }
}