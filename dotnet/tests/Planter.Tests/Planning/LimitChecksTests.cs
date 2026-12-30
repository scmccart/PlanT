using System.Linq;

using Planter.Operators;
using Planter.Planning;
using Planter.Terms;
using Planter.Unification;

using Xunit;

using static Planter.Tests.Planning.ForwardWorld;

namespace Planter.Tests.Planning;

/// <summary>The limit value and the two tests of whether one is broken.</summary>
public class LimitChecksTests
{
    private static Limit Of(int count, string key, string patterns) =>
        new(count, key.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(static name => new Variable(name)), Facts(patterns));

    private static readonly Limit OnePlace = Of(1, "", "at(robot,?place)");

    private static readonly Limit OneHome = Of(1, "item", "in(?item,?room) holding(?item)");

    private static string[]? Broken(Limit limit, string state) =>
        LimitChecks.BrokenIn(limit, StateOf(state)) is { } facts ? [.. facts.Select(static fact => fact.ToString())] : null;

    private static bool Breaks(Limit limit, string conditions, Substitution? theta = null) =>
        LimitChecks.BrokenBy(limit, Facts(conditions), theta ?? Substitution.Empty) is not null;

    [Fact]
    public void AKeyIsASet()
    {
        var once = Of(1, "a b", "on(?a,?b)");

        Assert.Equal(once, Of(1, "b a b", "on(?a,?b)"));
        Assert.Equal(once.GetHashCode(), Of(1, "b a b", "on(?a,?b)").GetHashCode());
        Assert.Equal("limit 1 per ?a, ?b on(?a, ?b)", once.ToString());
        Assert.NotEqual(once, Of(1, "a", "on(?a,?b)"));
        Assert.NotEqual(once, Of(2, "a b", "on(?a,?b)"));
        Assert.NotEqual(once, Of(1, "a b", "on(?b,?a)"));
    }

    [Fact]
    public void ALimitIsWrittenAsTheLanguageWritesIt()
    {
        Assert.Equal("limit 1 per ?item in(?item, ?room), holding(?item)", OneHome.ToString());
        Assert.Equal("limit 1 at(robot, ?place)", OnePlace.ToString());
    }

    [Fact]
    public void AStateWithOnePlaceKeepsTheLimitAndOneWithTwoBreaksIt()
    {
        Assert.Null(Broken(OnePlace, "at(robot,hall)"));
        Assert.Equal(
            ["at(robot, hall)", "at(robot, lab)"],
            Broken(OnePlace, "at(robot,lab) at(cart,hall) at(robot,hall)")!);
    }

    [Fact]
    public void AKeyCountsEachValueApartOverTwoKindsOfFact()
    {
        Assert.Null(Broken(OneHome, "in(badge,office) holding(parcel)"));
        Assert.Equal(2, Broken(OneHome, "in(badge,office) holding(badge)")?.Length);
    }

    [Fact]
    public void ARepeatedVariableCountsOnlyFactsWithEqualArguments()
    {
        var limit = Of(1, "", "linked(?x,?x)");

        Assert.Null(Broken(limit, "linked(a,a) linked(a,b)"));
        Assert.NotNull(Broken(limit, "linked(a,a) linked(b,b)"));

        // linked(b, ?q) can become a fact that does not count.
        Assert.False(Breaks(limit, "linked(a,a) linked(b,?q)"));
        Assert.True(Breaks(limit, "linked(a,a) linked(b,b)"));
    }

    [Fact]
    public void AFactThatMatchesTwoPatternsCountsOnce()
    {
        var limit = Of(1, "", "at(robot,?p) at(?u,hall)");

        Assert.Null(Broken(limit, "at(robot,hall)"));
        Assert.False(Breaks(limit, "at(robot,hall)"));
    }

    [Fact]
    public void ConditionsThatCouldBeOneFactBreakNothing()
    {
        Assert.False(Breaks(OnePlace, "at(robot,?x) at(robot,?y)"));
        Assert.False(Breaks(OnePlace, "at(robot,lab) at(robot,?y)"));
        Assert.True(Breaks(OnePlace, "at(robot,lab) at(robot,office)"));

        // ?u may be another unit.
        Assert.False(Breaks(OnePlace, "at(robot,lab) at(?u,office)"));
    }

    [Fact]
    public void UnboundKeysAreTheSameOnlyWhenTheyAreOneVariable()
    {
        Assert.True(Breaks(OneHome, "in(?i,lab) holding(?i)"));
        Assert.False(Breaks(OneHome, "in(?i,lab) holding(?j)"));

        var bound = Unifier.Unify(Facts("k(?i)")[0], Facts("k(badge)")[0], Substitution.Empty);
        Assert.False(Breaks(OneHome, "in(?i,lab) holding(badge)"));
        Assert.True(Breaks(OneHome, "in(?i,lab) holding(badge)", bound));
    }

    [Fact]
    public void ACountOfTwoIsBrokenByThree()
    {
        var limit = Of(2, "", "holding(?item,?hand)");

        Assert.False(Breaks(limit, "holding(a,?h) holding(b,?h)"));
        Assert.True(Breaks(limit, "holding(a,?h) holding(b,?h) holding(c,?h)"));
    }

    [Fact]
    public void TheBreakingConditionsAreInTheCanonicalOrderWhateverTheOrderGiven()
    {
        var breaking = LimitChecks.BrokenBy(OnePlace, Facts("at(robot,office) at(robot,lab)"), Substitution.Empty);

        Assert.Equal(["at(robot, lab)", "at(robot, office)"], breaking!.Value.Select(static fact => fact.ToString()));
    }
}