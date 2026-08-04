using PlanT.Planning;

using Xunit;

namespace PlanT.Tests.Planning;

public class PlanningFailureTests
{
    [Theory]
    [InlineData(PlanningFailureKind.SearchExhausted)]
    [InlineData(PlanningFailureKind.IterationLimitReached)]
    [InlineData(PlanningFailureKind.TimeoutReached)]
    [InlineData(PlanningFailureKind.Cancelled)]
    [InlineData(PlanningFailureKind.UngroundPlanStep)]
    public void Constructor_RoundTripsKindAndDiagnostics(PlanningFailureKind kind)
    {
        var diagnostics = new PlanningDiagnostics(1, TimeSpan.Zero, [], 0, false);

        var failure = new PlanningFailure(kind, diagnostics);

        Assert.Equal(kind, failure.Kind);
        Assert.Equal(diagnostics, failure.Diagnostics);
        Assert.Null(failure.Ungrounded);
    }

    [Fact]
    public void Constructor_UngroundPlanStep_RoundTripsUngrounded()
    {
        var diagnostics = new PlanningDiagnostics(1, TimeSpan.Zero, [], 0, false);
        var ungrounded = new UngroundedStep("Explore", "?to");

        var failure = new PlanningFailure(PlanningFailureKind.UngroundPlanStep, diagnostics, ungrounded);

        Assert.Equal(PlanningFailureKind.UngroundPlanStep, failure.Kind);
        Assert.Equal(ungrounded, failure.Ungrounded);
    }

    [Fact]
    public void EqualValues_BuiltSeparately_AreEqual()
    {
        var diagnostics = new PlanningDiagnostics(1, TimeSpan.Zero, [], 0, false);

        var a = new PlanningFailure(PlanningFailureKind.SearchExhausted, diagnostics);
        var b = new PlanningFailure(PlanningFailureKind.SearchExhausted, diagnostics);

        Assert.Equal(a, b);
    }

    [Fact]
    public void DifferentKind_AreNotEqual()
    {
        var diagnostics = new PlanningDiagnostics(1, TimeSpan.Zero, [], 0, false);

        var a = new PlanningFailure(PlanningFailureKind.SearchExhausted, diagnostics);
        var b = new PlanningFailure(PlanningFailureKind.IterationLimitReached, diagnostics);

        Assert.NotEqual(a, b);
    }
}