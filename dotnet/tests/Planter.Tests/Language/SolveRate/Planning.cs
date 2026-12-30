using System.Collections.Immutable;
using System.Linq;

using Planter.Goals;
using Planter.Language;
using Planter.Planning;

namespace Planter.Tests.Language.SolveRate;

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

/// <summary>What a configuration promises about the goals the reference calls solvable.</summary>
/// <param name="Cheapest">Every plan costs the least cost.</param>
/// <param name="ExhaustionIsProof"><c>SearchExhausted</c> is proof that no plan exists.</param>
internal sealed record Guarantees(bool Cheapest, bool ExhaustionIsProof);

/// <summary>The planning calls of one world under one configuration.</summary>
internal static class Planning
{
    /// <summary>The search a configuration's calls run: the one it names, or the library's default.</summary>
    private static PlanningStrategy StrategyOf(ConfigurationOptions configuration)
    {
        var strategy = configuration.Strategy ?? new PlannerOptions().Strategy;
        return strategy is BackwardStrategy backward && configuration.BranchOverTiedConditions is bool branch
            ? backward with { BranchOverTiedConditions = branch }
            : strategy;
    }

    /// <summary>
    /// The guarantees of the strategy of <paramref name="configuration"/>
    /// (<c>docs/designs/planner.md</c>, "Planning Strategies"). A limit on the plan's length takes
    /// both away, because the reference has none.
    /// </summary>
    public static Guarantees GuaranteesOf(ConfigurationOptions configuration)
    {
        var unlimited = configuration.MaxPlanLength is null;
        return new Guarantees(unlimited && StrategyOf(configuration) is ForwardStrategy, unlimited);
    }

    /// <summary>
    /// The two bounds and the configuration's options, and nothing else: no timeout, no
    /// cancellation, and no candidate ordering.
    /// </summary>
    public static PlannerOptions Options(Bounds bounds, ConfigurationOptions configuration)
    {
        var options = new PlannerOptions
        {
            Strategy = StrategyOf(configuration),
            MaxIterations = bounds.MaxIterations,
            MaxNodesCreated = bounds.MaxNodesCreated,
        };
        if (configuration.MaxPlanLength is int length)
        {
            options = options with { MaxPlanLength = length };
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