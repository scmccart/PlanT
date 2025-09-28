using System.Collections.Immutable;

namespace PlanT;


internal sealed class DefaultPlanStepExtractor : IPlanStepExtractor
{
    public IReadOnlyList<PlanStep> ExtractSteps(IReadOnlyList<PlanningStep> steps)
    {
        if (steps.Count == 0)
        {
            return Array.Empty<PlanStep>();
        }

        var orderedSteps = steps.OrderBy(step => step.Index);
        var builder = ImmutableArray.CreateBuilder<PlanStep>(steps.Count);

        foreach (var step in orderedSteps)
        {
            builder.Add(new PlanStep(step.AppliedOperators));
        }

        return builder.ToImmutable();
    }
}