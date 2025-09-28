using System.Collections;
using System.Collections.Immutable;

using static PlanT.Tests.KettleModel;

namespace PlanT.Tests;

public class DefaultPlanStepExtractorTests
{
    [Fact]
    public void ExtractSteps_ReturnsEmpty_WhenNoPlanningSteps()
    {
        var extractor = new DefaultPlanStepExtractor();

        var planSteps = extractor.ExtractSteps(Array.Empty<PlanningStep>());

        planSteps.ShouldBeEmpty();
    }

    [Fact]
    public void ExtractSteps_OrdersByIndex_AndMapsOperators()
    {
        var step1 = new PlanningStep(
            1,
            new State(Array.Empty<IStructuralEquatable>()),
            ImmutableArray.Create(Fill("kettle1")));

        var step0 = new PlanningStep(
            0,
            new State(Array.Empty<IStructuralEquatable>()),
            ImmutableArray.Create(Light("burner1")));

        var step2 = new PlanningStep(
            2,
            new State(Array.Empty<IStructuralEquatable>()),
            ImmutableArray.Create(Boil("kettle1", "burner1")));

        var extractor = new DefaultPlanStepExtractor();

        var planSteps = extractor.ExtractSteps(new[] { step1, step0, step2 }).ToList();

        planSteps.Count.ShouldBe(3);
        planSteps.Select(p => p.Operators.Single().Name).ShouldBe(["Light", "Fill", "Boil"]);
        planSteps[0].Operators.ShouldBe(step0.AppliedOperators);
        planSteps[1].Operators.ShouldBe(step1.AppliedOperators);
        planSteps[2].Operators.ShouldBe(step2.AppliedOperators);
    }
}