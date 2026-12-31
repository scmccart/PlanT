using Planter.Operators;
using Planter.Plans;
using Planter.States;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// Epic 04/05's shared plan checks. <see cref="AssertPlanIsSound"/> now delegates to
/// <see cref="Plan.Simulate(State)"/> — Epic 05's real implementation of the fold this helper used
/// to duplicate by hand — so tests and hosts share exactly one implementation of "does this plan
/// actually work". <see cref="AssertValidateAgreesWithSimulate"/> is the agreement property
/// (<c>Validate(s).IsValid</c> ⟺ <c>Simulate(s)</c> succeeds and the goal holds in its
/// <see cref="SimulationTrace.Final"/>); <see cref="AssertPlanIsSound"/> calls it on every sound
/// plan, so every existing call site across the suite exercises the property mechanically,
/// without each test needing to ask for it explicitly. <see cref="CreateSchemas"/> is the
/// throw-on-failure <see cref="SchemaSet.Create"/> wrapper every Planning test needs to turn a
/// handful of <see cref="OperatorSchema"/> literals into a validated set — shared here instead of
/// re-declared per test class.
/// </summary>
internal static class PlanAssertions
{
    public static SchemaSet CreateSchemas(params OperatorSchema[] schemas)
    {
        var result = SchemaSet.Create(schemas);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"Test schema set failed validation: {string.Join("; ", result.Error.Select(static e => e.Message))}");
    }

    public static void AssertPlanIsSound(State initialState, Plan plan)
    {
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(plan);

        var result = plan.Simulate(initialState);
        if (!result.IsSuccess)
        {
            var failure = result.Error;
            Assert.Fail(
                $"Step {failure.FailedStepIndex} ('{failure.FailedStep}') failed: missing " +
                $"{string.Join(", ", failure.MissingPreconditions)}.");
            return;
        }

        Assert.True(
            plan.Goal.IsSatisfiedBy(result.Value.Final, out _), "The plan's goal did not hold in the final simulated state.");

        AssertValidateAgreesWithSimulate(initialState, plan);
    }

    /// <summary>
    /// The agreement property (Epic 05 design decisions 2–3): <c>Validate(s).IsValid</c> must
    /// equal "<c>Simulate(s)</c> succeeds and the goal holds in its <see cref="SimulationTrace.Final"/>
    /// state" — the same fold, computed two independent ways (a trace-free walk vs. a
    /// trace-materializing one), so they had better agree.
    /// </summary>
    public static void AssertValidateAgreesWithSimulate(State state, Plan plan)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(plan);

        var validity = plan.Validate(state);
        var simulation = plan.Simulate(state);
        var simulatedAndSatisfiesGoal =
            simulation.IsSuccess && plan.Goal.IsSatisfiedBy(simulation.Value.Final, out _);

        Assert.Equal(simulatedAndSatisfiesGoal, validity.IsValid);
    }
}