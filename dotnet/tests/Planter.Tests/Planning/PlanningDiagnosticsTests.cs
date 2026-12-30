using Planter.Planning;
using Planter.Terms;

using Xunit;

namespace Planter.Tests.Planning;

public class PlanningDiagnosticsTests
{
    private static GroundFact Mature(string tree) => new("mature", Constant.Of(tree));

    [Fact]
    public void Constructor_ValidValues_RoundTripsAllComponents()
    {
        var diagnostics = new PlanningDiagnostics(
            nodesExpanded: 42,
            nodesCreated: 50,
            elapsed: TimeSpan.FromSeconds(1),
            closestGoalSet: [Mature("oak3")],
            closestPartialPlanLength: 2,
            planLengthBoundPruned: true);

        Assert.Equal(42, diagnostics.NodesExpanded);
        Assert.Equal(50, diagnostics.NodesCreated);
        Assert.Equal(TimeSpan.FromSeconds(1), diagnostics.Elapsed);
        Assert.Equal<Fact>([Mature("oak3")], diagnostics.ClosestGoalSet);
        Assert.Equal(2, diagnostics.ClosestPartialPlanLength);
        Assert.True(diagnostics.PlanLengthBoundPruned);
    }

    [Fact]
    public void Constructor_EmptyClosestGoalSet_IsLegal()
    {
        var diagnostics = new PlanningDiagnostics(0, 0, TimeSpan.Zero, [], 0, false);

        Assert.Empty(diagnostics.ClosestGoalSet);
    }

    [Fact]
    public void Constructor_NegativeNodesExpanded_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PlanningDiagnostics(-1, 0, TimeSpan.Zero, [], 0, false));
    }

    [Fact]
    public void Constructor_NegativeNodesCreated_ThrowsArgumentOutOfRangeException()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(
            () => new PlanningDiagnostics(0, -1, TimeSpan.Zero, [], 0, false));
        Assert.Equal("nodesCreated", exception.ParamName);
    }

    [Fact]
    public void Equality_DistinguishesNodesCreated()
    {
        var one = new PlanningDiagnostics(1, 5, TimeSpan.Zero, [], 0, false);
        var same = new PlanningDiagnostics(1, 5, TimeSpan.Zero, [], 0, false);
        var other = new PlanningDiagnostics(1, 6, TimeSpan.Zero, [], 0, false);

        Assert.Equal(one, same);
        Assert.Equal(one.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(one, other);
    }

    [Fact]
    public void Constructor_NegativeElapsed_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PlanningDiagnostics(0, 0, TimeSpan.FromSeconds(-1), [], 0, false));
    }

    [Fact]
    public void Constructor_NullClosestGoalSet_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(
            () => new PlanningDiagnostics(0, 0, TimeSpan.Zero, null!, 0, false));
    }

    [Fact]
    public void Constructor_NegativeClosestPartialPlanLength_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new PlanningDiagnostics(0, 0, TimeSpan.Zero, [], -1, false));
    }

    [Fact]
    public void EqualValues_BuiltSeparately_AreEqualWithSameHash()
    {
        var a = new PlanningDiagnostics(5, 5, TimeSpan.FromSeconds(2), [Mature("oak3")], 1, false);
        var b = new PlanningDiagnostics(5, 5, TimeSpan.FromSeconds(2), [Mature("oak3")], 1, false);

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void DifferentClosestGoalSet_AreNotEqual()
    {
        var a = new PlanningDiagnostics(5, 5, TimeSpan.Zero, [Mature("oak3")], 1, false);
        var b = new PlanningDiagnostics(5, 5, TimeSpan.Zero, [Mature("birch7")], 1, false);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void DifferentNodesExpanded_AreNotEqual()
    {
        var a = new PlanningDiagnostics(5, 5, TimeSpan.Zero, [], 0, false);
        var b = new PlanningDiagnostics(6, 5, TimeSpan.Zero, [], 0, false);

        Assert.NotEqual(a, b);
    }
}