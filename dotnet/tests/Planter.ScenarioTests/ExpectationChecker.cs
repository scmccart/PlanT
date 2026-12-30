using System.Collections.Immutable;
using System.Linq;

using Planter.Numbers;
using Planter.Operators;
using Planter.Planning;
using Planter.Plans;
using Planter.States;
using Planter.Terms;

using Xunit;

namespace Planter.ScenarioTests;

/// <summary>
/// Checks a scenario's <see cref="Expectation"/> against the actual outcome of registering its
/// schemas and, unless that outcome is itself the expectation (<see cref="ExpectSchemaRejection"/>),
/// running the planner. Every divergence is reported through <see cref="Assert.Fail(string)"/>
/// with a message naming the scenario and the specific mismatch (design decision 5), never a bare
/// framework assertion — a contributor reading test output should never need planner source to
/// understand why a scenario failed.
/// </summary>
internal static class ExpectationChecker
{
    /// <summary>
    /// Registers <paramref name="scenario"/>'s schemas and checks its expectation. For
    /// <see cref="ExpectSchemaRejection"/> the registration outcome IS the expectation and the
    /// check stops there; every other expectation requires registration to succeed and then runs
    /// <see cref="Planner.Plan"/>.
    /// </summary>
    public static void Check(string scenarioLabel, Scenario scenario)
    {
        var schemaResult = scenario.Register();

        if (scenario.Expectation is ExpectSchemaRejection expectRejection)
        {
            CheckSchemaRejection(scenarioLabel, expectRejection, schemaResult);
            return;
        }

        if (!schemaResult.IsSuccess)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': schema registration failed unexpectedly: "
                + $"{DescribeErrors(schemaResult.Error)}");
        }

        var planResult = Planner.Plan(scenario.InitialState, schemaResult.Value, scenario.Goal, scenario.Options);

        ReportNodesExpanded(scenarioLabel, planResult);

        // Captured before planResult's success/failure branches are inspected below: the
        // "default" ordering case is this very run, so the invariance check (when a
        // nodesExpanded pin is present) re-plans under the other ten orderings only — eleven
        // planning runs total per pinned scenario, matching the design's "The cost is eleven
        // planning runs per pinned scenario", not twelve.
        var defaultNodesExpanded = planResult.IsSuccess
            ? planResult.Value.Diagnostics.NodesExpanded
            : planResult.Error.Diagnostics.NodesExpanded;

        switch (scenario.Expectation)
        {
            case ExpectAlreadySatisfied:
                CheckAlreadySatisfied(scenarioLabel, planResult);
                break;
            case ExpectPlanningFailure expectFailure:
                CheckLimit(scenarioLabel, scenario.Limits, expectFailure, planResult);
                CheckPlanningFailure(scenarioLabel, expectFailure, scenario, planResult);
                CheckOptionalNodesExpandedInvariant(
                    scenarioLabel, scenario, schemaResult.Value, expectFailure.NodesExpanded, defaultNodesExpanded);
                break;
            case ExpectPlan expectPlan:
                CompareWithForward(scenarioLabel, scenario, schemaResult.Value, planResult);
                CheckPlan(scenarioLabel, expectPlan, planResult, scenario);
                CheckOptionalNodesExpandedInvariant(
                    scenarioLabel, scenario, schemaResult.Value, expectPlan.NodesExpanded, defaultNodesExpanded);
                break;
            default:
                throw new NotSupportedException(
                    $"Scenario '{scenarioLabel}': unknown expectation type '{scenario.Expectation.GetType()}'.");
        }
    }

    /// <summary>
    /// Runs <see cref="CheckNodesExpandedInvariant"/> when <paramref name="nodesExpanded"/> carries
    /// a pin, otherwise does nothing. Shared by the <see cref="ExpectPlanningFailure"/> and
    /// <see cref="ExpectPlan"/> branches of <see cref="Check"/>, which both carry an optional pin
    /// checked the same way.
    /// </summary>
    private static void CheckOptionalNodesExpandedInvariant(
        string scenarioLabel, Scenario scenario, SchemaSet schemas, int? nodesExpanded, int defaultNodesExpanded)
    {
        if (nodesExpanded is not int expected)
        {
            return;
        }

        if (scenario.Options.Strategy is BackwardStrategy)
        {
            CheckNodesExpandedInvariant(scenarioLabel, scenario, schemas, expected, defaultNodesExpanded);
        }
        else
        {
            CheckNodesExpandedFromBothFactOrders(scenarioLabel, scenario, schemas, expected, defaultNodesExpanded);
        }
    }

    // A forward strategy reads no candidate ordering, and the order of the start facts must not
    // matter to it (corpus/FORMAT.md, "Fact-order invariance under a forward strategy").
    private static void CheckNodesExpandedFromBothFactOrders(
        string scenarioLabel, Scenario scenario, SchemaSet schemas, int expected, int asWritten)
    {
        if (asWritten != expected)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected {expected} nodes expanded but got {asWritten} from the facts "
                + "as written.");
        }

        var reversedState = State.From(scenario.FactsAsWritten.Reverse());
        var result = Planner.Plan(reversedState, schemas, scenario.Goal, scenario.Options);
        var reversed = result.IsSuccess
            ? result.Value.Diagnostics.NodesExpanded
            : result.Error.Diagnostics.NodesExpanded;
        if (reversed != expected)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected {expected} nodes expanded but got {reversed} with the facts "
                + "in reverse order.");
        }
    }

    // A backward scenario that expects a plan is planned once more with forward, whose plan must
    // cost no more (corpus/FORMAT.md, "Every backward plan is planned forward too").
    private static void CompareWithForward(
        string scenarioLabel, Scenario scenario, SchemaSet schemas, Result<PlanningSuccess, PlanningFailure> backward)
    {
        if (scenario.Options.Strategy is not BackwardStrategy || !backward.IsSuccess)
        {
            return;
        }

        var options = scenario.Options with { Strategy = PlanningStrategy.Forward };
        var forward = Planner.Plan(scenario.InitialState, schemas, scenario.Goal, options);
        if (forward.IsSuccess)
        {
            var cost = forward.Value.Plan.TotalCost.Value;
            var limit = backward.Value.Plan.TotalCost.Value;
            if (cost > limit)
            {
                Assert.Fail(
                    $"Scenario '{scenarioLabel}': the plan of 'forward' costs {cost}, and that of 'backward' "
                    + $"costs {limit}: [{forward.Value.Plan}].");
            }

            return;
        }

        var accepted = forward.Error.Kind == PlanningFailureKind.StrategyCannotHandleModel
            && schemas.Schemas.Any(static schema => schema.Parameters.Any(parameter =>
                !schema.Preconditions.Any(need => need.Arguments.Contains(parameter))));
        if (!accepted)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': 'backward' returned a plan and 'forward' failed with "
                + $"'{forward.Error.Kind}'.");
        }
    }

    /// <summary>
    /// Checks a <c>nodesExpanded</c> pin under all eleven orderings corpus/FORMAT.md's "Optional
    /// node-count pin" specifies (the default, canonical ascending, canonical reversed, and eight
    /// seeded shuffles) — a scenario whose pinned count depends on candidate order is a scenario
    /// bug, caught here rather than left to luck (design "The <c>nodesExpanded</c> expectation").
    /// The default ordering is the run with no comparer supplied, in which the planner tries a
    /// condition's matching facts in the canonical condition order, so it gives the same count as
    /// the canonical-ascending case. <paramref name="defaultNodesExpanded"/> is the count
    /// <see cref="Check"/> already measured for it, reused here instead of re-planning under it a
    /// second time.
    /// </summary>
    private static void CheckNodesExpandedInvariant(
        string scenarioLabel, Scenario scenario, SchemaSet schemas, int expected, int defaultNodesExpanded)
    {
        var cases = NodesExpandedInvariance.BuildCases(scenario.InitialState.Facts, scenario.Name);

        NodesExpandedInvariance.CheckAllOrderings(scenarioLabel, expected, cases, @case =>
        {
            if (@case.Ordering is null)
            {
                return defaultNodesExpanded;
            }

            var options = scenario.Options with
            {
                Strategy = (BackwardStrategy)scenario.Options.Strategy with { CandidateOrdering = @case.Ordering },
            };
            var result = Planner.Plan(scenario.InitialState, schemas, scenario.Goal, options);
            return result.IsSuccess ? result.Value.Diagnostics.NodesExpanded : result.Error.Diagnostics.NodesExpanded;
        });
    }

    /// <summary>
    /// Task 1's baseline-measurement hook (epic 14 plan): prints <c>nodesExpanded</c> for
    /// <paramref name="scenarioLabel"/> when the <c>PLANTER_REPORT_NODES_EXPANDED</c> environment
    /// variable is set to anything at all, and is silent otherwise so an ordinary test run is
    /// unchanged. Covers both outcomes a scenario with a planner call can produce - both
    /// <see cref="PlanningSuccess"/> and <see cref="PlanningFailure"/> carry
    /// <c>Diagnostics.NodesExpanded</c> - so a scenario whose expectation is
    /// <see cref="ExpectSchemaRejection"/> (no planner call at all) is the only kind never
    /// reported; <see cref="Check"/> returns before this is ever reached for that case.
    /// </summary>
    private static void ReportNodesExpanded(string scenarioLabel, Result<PlanningSuccess, PlanningFailure> planResult)
    {
        if (Environment.GetEnvironmentVariable("PLANTER_REPORT_NODES_EXPANDED") is null)
        {
            return;
        }

        var nodesExpanded = planResult.IsSuccess
            ? planResult.Value.Diagnostics.NodesExpanded
            : planResult.Error.Diagnostics.NodesExpanded;

        Console.WriteLine($"nodesExpanded: {scenarioLabel} = {nodesExpanded}");
    }

    private static void CheckSchemaRejection(
        string scenarioLabel, ExpectSchemaRejection expected, Result<SchemaSet, SchemaValidationErrors> schemaResult)
    {
        if (schemaResult.IsSuccess)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected schema registration to fail with "
                + $"[{string.Join(", ", expected.ErrorKinds)}] but it succeeded.");
        }

        var actualKinds = schemaResult.Error.Select(static error => error.Kind).ToHashSet();
        var missing = expected.ErrorKinds.Where(kind => !actualKinds.Contains(kind)).ToImmutableArray();

        if (!missing.IsEmpty)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected schema rejection to include "
                + $"[{string.Join(", ", missing)}] but the errors were {DescribeErrors(schemaResult.Error)}.");
        }
    }

    private static void CheckAlreadySatisfied(string scenarioLabel, Result<PlanningSuccess, PlanningFailure> planResult)
    {
        if (!planResult.IsSuccess)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected the goal already satisfied (empty plan) but planning "
                + $"failed with '{planResult.Error.Kind}'.");
        }

        var plan = planResult.Value.Plan;
        if (!plan.IsEmpty)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected the empty plan (goal already satisfied) but planner "
                + $"returned [{plan}] (cost {plan.TotalCost.Value}).");
        }

        var nodesExpanded = planResult.Value.Diagnostics.NodesExpanded;
        if (nodesExpanded != 0)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected zero nodes expanded (goal already satisfied) but planner "
                + $"reported {nodesExpanded}.");
        }
    }

    /// <summary>
    /// corpus/FORMAT.md, "Expectation kinds": a <c>nodeLimitReached</c> failure must have created
    /// exactly as many nodes as the limit the scenario ran under, its own or the library default.
    /// Any other kind of failure is not checked here.
    /// </summary>
    internal static void CheckNodesCreatedAtTheLimit(
        string scenarioLabel, PlanningFailureKind kind, int? nodeLimitInForce, int nodesCreated)
    {
        if (kind == PlanningFailureKind.NodeLimitReached && nodeLimitInForce != nodesCreated)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected nodesCreated to equal the created-node limit in force "
                + $"({(nodeLimitInForce is int limit ? limit.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none")}) "
                + $"but got {nodesCreated}.");
        }
    }

    // What a failure says about a limit (corpus/FORMAT.md, "Limit shape"): which one, where it
    // broke, and that nothing was searched when no search was needed. A failure that should name no
    // limit must name none. A plan is reported by the check of the kind.
    private static void CheckLimit(
        string scenarioLabel,
        ImmutableArray<Limit> limits,
        ExpectPlanningFailure expected,
        Result<PlanningSuccess, PlanningFailure> planResult)
    {
        if (planResult.IsSuccess)
        {
            return;
        }

        var failure = planResult.Error;
        var named = failure.Breach?.Limit ?? failure.ImpossibleBy;
        var expectedLimit = expected.BrokenLimit is int position ? limits[position] : null;
        if (named != expectedLimit)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected the failure to name the limit '{expectedLimit}' but it names "
                + $"'{named}'.");
        }

        var step = failure.Breach?.StepIndex;
        if (step != expected.BrokenAtStep)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected the limit to break at step '{expected.BrokenAtStep}' but got "
                + $"'{step}'.");
        }

        var created = failure.Diagnostics.NodesCreated;
        if (named is not null && step is null && created != 0)
        {
            Assert.Fail($"Scenario '{scenarioLabel}': expected no search but {created} nodes were created.");
        }
    }

    private static void CheckPlanningFailure(
        string scenarioLabel,
        ExpectPlanningFailure expected,
        Scenario scenario,
        Result<PlanningSuccess, PlanningFailure> planResult)
    {
        var options = scenario.Options;
        if (planResult.IsSuccess)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected planning failure '{expected.FailureKind}' but planner "
                + $"returned a plan: [{planResult.Value.Plan}].");
        }

        var actualKind = planResult.Error.Kind;
        if (actualKind != expected.FailureKind)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected planning failure '{expected.FailureKind}' but got "
                + $"'{actualKind}'.");
        }

        var diagnostics = planResult.Error.Diagnostics;
        CheckNodesCreatedAtTheLimit(scenarioLabel, actualKind, options.MaxNodesCreated, diagnostics.NodesCreated);

        if (actualKind is PlanningFailureKind.StrategyCannotHandleModel)
        {
            var actual = planResult.Error.Refusal is { } refusal ? Describe(refusal) : null;
            if (actual != expected.Refusal)
            {
                Assert.Fail(
                    $"Scenario '{scenarioLabel}': expected the refusal {expected.Refusal} but got {actual}.");
            }
        }

        // No refusal comes after a node, and neither does the ground-step limit when setup makes
        // every step, which it does unless some schema adds a sum.
        var beforeAnyNode = actualKind switch
        {
            PlanningFailureKind.StrategyCannotHandleModel => true,
            PlanningFailureKind.GroundStepLimitReached =>
                scenario.Schemas.All(static schema => schema.AddList.All(static effect => effect is FactEffect)),
            _ => false,
        };
        if (beforeAnyNode && (diagnostics.NodesExpanded != 0 || diagnostics.NodesCreated != 0))
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': '{actualKind}' comes before the search, but the planner reported "
                + $"{diagnostics.NodesExpanded} nodes expanded and {diagnostics.NodesCreated} created.");
        }

        if (actualKind is PlanningFailureKind.GroundStepLimitReached && diagnostics.GroundSteps != options.MaxGroundSteps)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected the ground-step count to equal the limit in force "
                + $"({options.MaxGroundSteps}) but got {diagnostics.GroundSteps}.");
        }

        if (expected.UngroundedSchema is { } expectedSchema)
        {
            var actualSchema = planResult.Error.Ungrounded?.SchemaName;
            if (actualSchema != expectedSchema)
            {
                Assert.Fail(
                    $"Scenario '{scenarioLabel}': expected ungroundedSchema '{expectedSchema}' but got "
                    + $"'{actualSchema}'.");
            }
        }

        if (expected.UngroundedSymbol is { } expectedSymbol)
        {
            var actualSymbol = planResult.Error.Ungrounded?.OffendingSymbol;
            if (actualSymbol != expectedSymbol)
            {
                Assert.Fail(
                    $"Scenario '{scenarioLabel}': expected ungroundedSymbol '{expectedSymbol}' but got "
                    + $"'{actualSymbol}'.");
            }
        }
    }

    // The refusal in the form a scenario writes it.
    private static ExpectedRefusal Describe(StrategyRefusal refusal) => refusal.Reason switch
    {
        UnboundParameter unbound => new ParameterRefusal(
            refusal.Operator ?? throw new InvalidOperationException("A parameter belongs to an operator."),
            unbound.Parameter.ToString()),
        UsesNumbers => new NumbersRefusal(refusal.Operator),
        _ => throw new NotSupportedException($"The corpus format has no form for the refusal '{refusal}'."),
    };

    private static void CheckPlan(
        string scenarioLabel, ExpectPlan expected, Result<PlanningSuccess, PlanningFailure> planResult, Scenario scenario)
    {
        if (!planResult.IsSuccess)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected a plan but planning failed with '{planResult.Error.Kind}'.");
        }

        var plan = planResult.Value.Plan;

        if (expected.Steps is { } expectedSteps)
        {
            var matches = plan.Steps.Length == expectedSteps.Length
                && plan.Steps.Zip(expectedSteps, StepMatches).All(static match => match);

            if (!matches)
            {
                Assert.Fail(
                    $"Scenario '{scenarioLabel}': expected plan [{string.Join(", ", expectedSteps)}] but planner "
                    + $"returned [{string.Join(", ", plan.Steps)}].");
            }
        }

        if (expected.Length is int expectedLength && plan.Steps.Length != expectedLength)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected a plan of length {expectedLength} but planner returned "
                + $"{plan.Steps.Length} steps: [{plan}].");
        }

        if (expected.TotalCost is { } expectedCost && plan.TotalCost.Value != expectedCost.Value)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected total cost {expectedCost.Value} but planner returned "
                + $"{plan.TotalCost.Value} for plan [{plan}].");
        }

        if (expected.MaxTotalCost is { } maxCost && plan.TotalCost.Value > maxCost.Value)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': expected total cost <= {maxCost.Value} but planner returned "
                + $"{plan.TotalCost.Value} for plan [{plan}].");
        }

        // Soundness (design decision 2): every "plan" expectation is checked by simulating the
        // returned plan from the scenario's facts and confirming the goal holds in the final
        // state, regardless of which property fields were specified above — a property-based
        // expectation must not be able to pass with an unsound plan.
        var simulation = plan.Simulate(scenario.InitialState);
        if (!simulation.IsSuccess)
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': plan [{plan}] failed to simulate at step "
                + $"{simulation.Error.FailedStepIndex} ('{simulation.Error.FailedStep}'); missing "
                + $"[{string.Join(", ", simulation.Error.MissingPreconditions)}].");
        }

        if (!scenario.Goal.IsSatisfiedBy(simulation.Value.Final, out _))
        {
            Assert.Fail(
                $"Scenario '{scenarioLabel}': plan [{plan}] simulated successfully but did not satisfy the goal "
                + $"[{string.Join(", ", scenario.Goal.Conditions)}] in the final state.");
        }
    }

    private static bool StepMatches(PlanStep step, GroundFact expected) =>
        step.SchemaName == expected.Functor && step.Arguments.SequenceEqual(expected.Arguments.Cast<Constant>());

    private static string DescribeErrors(SchemaValidationErrors errors) =>
        string.Join("; ", errors.Select(static error => error.Message));
}