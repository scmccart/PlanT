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
    public void Constructor_RoundTripsKindAndDiagnostics(PlanningFailureKind kind)
    {
        var diagnostics = new PlanningDiagnostics(1, TimeSpan.Zero, [], 0, false);

        var failure = new PlanningFailure(kind, diagnostics);

        Assert.Equal(kind, failure.Kind);
        Assert.Equal(diagnostics, failure.Diagnostics);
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