using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.Plans;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.Planning;

public class PlanningSuccessTests
{
    private static Plan EmptyPlan() => new([], Goal.Of(new GroundFact("hasFirewood")), new Cost(0));

    [Fact]
    public void Constructor_RoundTripsPlanAndDiagnostics()
    {
        var plan = EmptyPlan();
        var diagnostics = new PlanningDiagnostics(0, 0, TimeSpan.Zero, [], 0, false);

        var success = new PlanningSuccess(plan, diagnostics);

        Assert.Same(plan, success.Plan);
        Assert.Equal(diagnostics, success.Diagnostics);
    }

    [Fact]
    public void EqualValues_BuiltSeparately_AreEqual()
    {
        var plan = EmptyPlan();
        var diagnostics = new PlanningDiagnostics(0, 0, TimeSpan.Zero, [], 0, false);

        var a = new PlanningSuccess(plan, diagnostics);
        var b = new PlanningSuccess(plan, diagnostics);

        Assert.Equal(a, b);
    }
}