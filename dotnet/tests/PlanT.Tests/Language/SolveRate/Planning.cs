using System.Collections.Immutable;
using System.Linq;

using PlanT.Goals;
using PlanT.Language;
using PlanT.Planning;

namespace PlanT.Tests.Language.SolveRate;

/// <summary>What one planning call did.</summary>
internal abstract record Observation(int NodesExpanded, int NodesCreated);

/// <summary>A plan that validates against the start state.</summary>
internal sealed record Solved(double Cost, int NodesExpanded, int NodesCreated)
    : Observation(NodesExpanded, NodesCreated);

/// <summary>A plan that does not validate against the start state.</summary>
internal sealed record InvalidPlan(string Detail, int NodesExpanded, int NodesCreated)
    : Observation(NodesExpanded, NodesCreated);

/// <summary>A planning failure.</summary>
internal sealed record Failed(PlanningFailureKind Kind, int NodesExpanded, int NodesCreated)
    : Observation(NodesExpanded, NodesCreated);

/// <summary>The goals to plan in one world, with the bounds and the options of every call.</summary>
internal sealed record PlanningTask(
    string Text,
    ImmutableArray<ImmutableArray<string>> Goals,
    Bounds Bounds,
    ConfigurationOptions Options);

/// <summary>The planning calls of one world under one configuration.</summary>
internal static class Planning
{
    /// <summary>
    /// The two bounds and the configuration's options, and nothing else: no timeout, no
    /// cancellation, and no candidate ordering.
    /// </summary>
    public static PlannerOptions Options(Bounds bounds, ConfigurationOptions configuration)
    {
        var options = new PlannerOptions
        {
            Strategy = PlanningStrategy.Backward,
            MaxIterations = bounds.MaxIterations,
            MaxNodesCreated = bounds.MaxNodesCreated,
        };
        if (configuration.MaxPlanLength is int length)
        {
            options = options with { MaxPlanLength = length };
        }

        if (configuration.BranchOverTiedConditions is bool branch)
        {
            options = options with
            {
                Strategy = PlanningStrategy.Backward with { BranchOverTiedConditions = branch },
            };
        }

        return options;
    }

    /// <summary>
    /// Plans every goal of <paramref name="task"/>, in order. The task comes from a fixture that has
    /// been read, so a world that does not load or an unknown pool name is a defect in the runner and
    /// throws.
    /// </summary>
    public static ImmutableArray<Observation> Plan(PlanningTask task)
    {
        var document = DocumentLoader.Load(task.Text).Value;
        var pool = document.Goals.ToDictionary(
            named => named.Name!, named => named.Goal.Conditions[0], StringComparer.Ordinal);
        var options = Options(task.Bounds, task.Options);
        return [.. task.Goals.Select(Observation (names) =>
        {
            var goal = Goal.Of([.. names.Select(name => pool[name])]);
            var result = Planner.Plan(document.State, document.Schemas, goal, options);
            if (!result.IsSuccess)
            {
                var failure = result.Error;
                return new Failed(failure.Kind, failure.Diagnostics.NodesExpanded, failure.Diagnostics.NodesCreated);
            }

            var (plan, diagnostics) = result.Value;
            var validity = plan.Validate(document.State);
            return validity.IsValid
                ? new Solved(plan.TotalCost.Value, diagnostics.NodesExpanded, diagnostics.NodesCreated)
                : new InvalidPlan($"{validity.Kind}", diagnostics.NodesExpanded, diagnostics.NodesCreated);
        })];
    }
}