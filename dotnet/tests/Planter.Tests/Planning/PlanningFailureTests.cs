using Planter.Planning;

using Xunit;

namespace Planter.Tests.Planning;

public class PlanningFailureTests
{
    [Theory]
    [InlineData(PlanningFailureKind.SearchExhausted)]
    [InlineData(PlanningFailureKind.IterationLimitReached)]
    [InlineData(PlanningFailureKind.TimeoutReached)]
    [InlineData(PlanningFailureKind.Cancelled)]
    [InlineData(PlanningFailureKind.NodeLimitReached)]
    public void Of_RoundTripsKindAndDiagnostics(PlanningFailureKind kind)
    {
        var diagnostics = new PlanningDiagnostics(1, 1, TimeSpan.Zero, [], 0, false);

        var failure = PlanningFailure.Of(kind, diagnostics);

        Assert.Equal(kind, failure.Kind);
        Assert.Equal(diagnostics, failure.Diagnostics);
        Assert.Null(failure.Ungrounded);
    }

    /// <summary>
    /// A new member comes last so the numeric values of the kinds before it do not change, and a
    /// host that stored or switched on them is not moved by it.
    /// </summary>
    [Fact]
    public void Members_KeepTheirNumericValues()
    {
        var members = Enum.GetValues<PlanningFailureKind>();

        Assert.Equal(9, members.Length);
        Assert.Equal(
            [
                PlanningFailureKind.SearchExhausted,
                PlanningFailureKind.IterationLimitReached,
                PlanningFailureKind.TimeoutReached,
                PlanningFailureKind.Cancelled,
                PlanningFailureKind.UngroundPlanStep,
                PlanningFailureKind.NodeLimitReached,
                PlanningFailureKind.StrategyCannotHandleModel,
                PlanningFailureKind.GroundStepLimitReached,
                PlanningFailureKind.LimitBroken,
            ],
            members);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8], members.Select(static kind => (int)kind));
    }

    [Fact]
    public void UngroundPlanStep_RoundTripsUngrounded()
    {
        var diagnostics = new PlanningDiagnostics(1, 1, TimeSpan.Zero, [], 0, false);
        var ungrounded = new UngroundedStep("Explore", "?to");

        var failure = PlanningFailure.UngroundPlanStep(diagnostics, ungrounded);

        Assert.Equal(PlanningFailureKind.UngroundPlanStep, failure.Kind);
        Assert.Equal(diagnostics, failure.Diagnostics);
        Assert.Equal(ungrounded, failure.Ungrounded);
    }

    // The two illegal pairings. The third route to one — `failure with { Ungrounded = null }` — is
    // closed at compile time instead (every property is get-only, CS0200), so it has no runtime test.
    [Fact]
    public void Of_UngroundPlanStep_ThrowsBecauseThePayloadIsMissing()
    {
        var diagnostics = new PlanningDiagnostics(1, 1, TimeSpan.Zero, [], 0, false);

        var exception = Assert.Throws<ArgumentException>(
            () => PlanningFailure.Of(PlanningFailureKind.UngroundPlanStep, diagnostics));
        Assert.Equal("kind", exception.ParamName);
    }

    [Fact]
    public void UngroundPlanStep_NullUngrounded_Throws()
    {
        var diagnostics = new PlanningDiagnostics(1, 1, TimeSpan.Zero, [], 0, false);

        Assert.Throws<ArgumentNullException>(() => PlanningFailure.UngroundPlanStep(diagnostics, null!));
    }

    [Fact]
    public void NullDiagnostics_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PlanningFailure.Of(PlanningFailureKind.SearchExhausted, null!));
        Assert.Throws<ArgumentNullException>(
            () => PlanningFailure.UngroundPlanStep(null!, new UngroundedStep("Explore", "?to")));
    }

    [Fact]
    public void With_CopiesEveryField()
    {
        var diagnostics = new PlanningDiagnostics(1, 1, TimeSpan.Zero, [], 0, false);
        var failure = PlanningFailure.UngroundPlanStep(diagnostics, new UngroundedStep("Explore", "?to"));

        var copy = failure with { };

        Assert.Equal(failure, copy);
        Assert.NotNull(copy.Ungrounded);
    }

    [Fact]
    public void EqualValues_BuiltSeparately_AreEqual()
    {
        var diagnostics = new PlanningDiagnostics(1, 1, TimeSpan.Zero, [], 0, false);

        var a = PlanningFailure.Of(PlanningFailureKind.SearchExhausted, diagnostics);
        var b = PlanningFailure.Of(PlanningFailureKind.SearchExhausted, diagnostics);

        Assert.Equal(a, b);
    }

    [Fact]
    public void DifferentKind_AreNotEqual()
    {
        var diagnostics = new PlanningDiagnostics(1, 1, TimeSpan.Zero, [], 0, false);

        var a = PlanningFailure.Of(PlanningFailureKind.SearchExhausted, diagnostics);
        var b = PlanningFailure.Of(PlanningFailureKind.IterationLimitReached, diagnostics);

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void DifferentUngrounded_AreNotEqual()
    {
        var diagnostics = new PlanningDiagnostics(1, 1, TimeSpan.Zero, [], 0, false);

        var a = PlanningFailure.UngroundPlanStep(diagnostics, new UngroundedStep("Explore", "?to"));
        var b = PlanningFailure.UngroundPlanStep(diagnostics, new UngroundedStep("Explore", "?from"));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void ToString_NamesKindAndUngrounded()
    {
        var diagnostics = new PlanningDiagnostics(1, 1, TimeSpan.Zero, [], 0, false);

        var text = PlanningFailure.UngroundPlanStep(diagnostics, new UngroundedStep("Explore", "?to")).ToString();

        Assert.Contains("Kind = UngroundPlanStep", text, StringComparison.Ordinal);
        Assert.Contains("SchemaName = Explore", text, StringComparison.Ordinal);
    }
}