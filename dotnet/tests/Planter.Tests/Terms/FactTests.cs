using Planter.Terms;

using Xunit;

namespace Planter.Tests.Terms;

public class FactTests
{
    [Fact]
    public void PropositionalFact_IsGround()
    {
        Assert.True(new Fact("axeAvailable").IsGround);
    }

    [Fact]
    public void GroundMultiArgFact_IsGround()
    {
        Assert.True(new Fact("at", Constant.Of("agent"), Constant.Of("camp")).IsGround);
    }

    [Fact]
    public void PatternFact_IsNotGround()
    {
        Assert.False(new Fact("mature", new Variable("tree")).IsGround);
    }

    [Fact]
    public void PartiallyBoundFact_IsNotGround()
    {
        Assert.False(new Fact("at", Constant.Of("agent"), new Variable("place")).IsGround);
    }

    [Fact]
    public void TryGround_OnGroundFact_Succeeds_PreservingFunctorAndArguments()
    {
        var fact = new Fact("mature", Constant.Of("oak3"));

        var succeeded = fact.TryGround(out var ground);

        Assert.True(succeeded);
        Assert.NotNull(ground);
        Assert.Equal("mature", ground.Functor);
        Assert.Equal<Term>([Constant.Of("oak3")], ground.Arguments);
    }

    [Fact]
    public void TryGround_OnPropositionalFact_Succeeds_WithNoArguments()
    {
        var succeeded = new Fact("axeAvailable").TryGround(out var ground);

        Assert.True(succeeded);
        Assert.NotNull(ground);
        Assert.Equal("axeAvailable", ground.Functor);
        Assert.Empty(ground.Arguments);
    }

    [Fact]
    public void TryGround_OnPatternFact_Fails_WithNullOutput()
    {
        var succeeded = new Fact("mature", new Variable("tree")).TryGround(out var ground);

        Assert.False(succeeded);
        Assert.Null(ground);
    }

    [Fact]
    public void TryGround_OnAlreadyGroundFact_ReturnsSameInstance()
    {
        var alreadyGround = new GroundFact("mature", Constant.Of("oak3"));

        var succeeded = alreadyGround.TryGround(out var ground);

        Assert.True(succeeded);
        Assert.Same(alreadyGround, ground);
    }

    [Fact]
    public void SameFunctorAndArguments_AreEqualWithSameHash()
    {
        var a = new Fact("mature", Constant.Of("oak3"));
        var b = new Fact("mature", Constant.Of("oak3"));

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void DifferentFunctor_AreNotEqual()
    {
        var a = new Fact("mature", Constant.Of("oak3"));
        var b = new Fact("young", Constant.Of("oak3"));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void DifferentArity_AreNotEqual()
    {
        var a = new Fact("at", Constant.Of("agent"));
        var b = new Fact("at", Constant.Of("agent"), Constant.Of("camp"));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void DifferentArgument_AreNotEqual()
    {
        var a = new Fact("mature", Constant.Of("oak3"));
        var b = new Fact("mature", Constant.Of("birch7"));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void GroundFact_SameFunctorAndArguments_AreEqualWithSameHash()
    {
        var a = new GroundFact("mature", Constant.Of("oak3"));
        var b = new GroundFact("mature", Constant.Of("oak3"));

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void GroundFact_DifferentArgument_AreNotEqual()
    {
        var a = new GroundFact("mature", Constant.Of("oak3"));
        var b = new GroundFact("mature", Constant.Of("birch7"));

        Assert.NotEqual(a, b);
    }

    [Fact]
    public void GroundFact_AndEquivalentFact_AreEqual_BothDirections_WithSameHash()
    {
        Fact fact = new("mature", Constant.Of("oak3"));
        GroundFact ground = new("mature", Constant.Of("oak3"));

        Assert.Equal(fact, ground);
        Assert.Equal(ground, fact);
        Assert.True(fact.Equals(ground));
        Assert.True(ground.Equals(fact));
        Assert.True(((object)fact).Equals(ground));
        Assert.True(((object)ground).Equals(fact));
        Assert.True(fact == ground);
        Assert.True(ground == fact);
        Assert.Equal(fact.GetHashCode(), ground.GetHashCode());
    }

    [Fact]
    public void GroundFactPair_AreEqual_BothDirections()
    {
        Fact a = new GroundFact("mature", Constant.Of("oak3"));
        Fact b = new GroundFact("mature", Constant.Of("oak3"));

        Assert.Equal(a, b);
        Assert.Equal(b, a);
    }

    [Fact]
    public void GroundFact_AndNonEquivalentFact_AreNotEqual()
    {
        Fact fact = new("mature", Constant.Of("oak3"));
        GroundFact ground = new("mature", Constant.Of("birch7"));

        Assert.NotEqual(fact, ground);
        Assert.NotEqual(ground, fact);
    }

    [Fact]
    public void PropositionalFact_ToString_RendersFunctorOnly()
    {
        Assert.Equal("axeAvailable", new Fact("axeAvailable").ToString());
    }

    [Fact]
    public void PatternFact_ToString_RendersReferenceNotation()
    {
        Assert.Equal("mature(?tree)", new Fact("mature", new Variable("tree")).ToString());
    }

    [Fact]
    public void MultiArgFact_ToString_RendersReferenceNotation()
    {
        Assert.Equal(
            "at(agent, camp)",
            new Fact("at", Constant.Of("agent"), Constant.Of("camp")).ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyOrWhitespaceFunctor_ThrowsArgumentException(string functor)
    {
        var exception = Assert.Throws<ArgumentException>(() => new Fact(functor));

        Assert.Contains("empty", exception.Message, StringComparison.OrdinalIgnoreCase);
    }
}