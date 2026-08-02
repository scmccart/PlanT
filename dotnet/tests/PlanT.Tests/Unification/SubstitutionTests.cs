using PlanT.Terms;
using PlanT.Unification;

using Xunit;

namespace PlanT.Tests.Unification;

public class SubstitutionTests
{
    [Fact]
    public void Empty_HasNoBindings()
    {
        Assert.Equal(0, Substitution.Empty.Count);
    }

    [Fact]
    public void Walk_OnUnboundVariable_ReturnsTheVariableItself()
    {
        var variable = new Variable("tree");

        Assert.Same(variable, Substitution.Empty.Walk(variable));
    }

    [Fact]
    public void Walk_OnConstant_ReturnsTheConstant()
    {
        var constant = Constant.Of("oak3");

        Assert.Same(constant, Substitution.Empty.Walk(constant));
    }

    [Fact]
    public void Walk_OnDirectlyBoundVariable_ReturnsTheBoundTerm()
    {
        var x = new Variable("x");
        var oak3 = Constant.Of("oak3");
        var substitution = Substitution.Empty.Bind(x, oak3);

        Assert.Same(oak3, substitution.Walk(x));
    }

    [Fact]
    public void Walk_FollowsChainToItsEnd()
    {
        var x = new Variable("x");
        var y = new Variable("y");
        var oak3 = Constant.Of("oak3");
        var substitution = Substitution.Empty.Bind(x, y).Bind(y, oak3);

        Assert.Same(oak3, substitution.Walk(x));
    }

    [Fact]
    public void Walk_FollowsChainToAnUnboundVariable()
    {
        var x = new Variable("x");
        var y = new Variable("y");
        var substitution = Substitution.Empty.Bind(x, y);

        Assert.Same(y, substitution.Walk(x));
    }

    [Fact]
    public void Apply_OnTerm_FollowsChainLikeWalk()
    {
        var x = new Variable("x");
        var y = new Variable("y");
        var oak3 = Constant.Of("oak3");
        var substitution = Substitution.Empty.Bind(x, y).Bind(y, oak3);

        Assert.Same(oak3, substitution.Apply(x));
    }

    [Fact]
    public void Apply_OnFact_SubstitutesThroughChainsInAllArgumentPositions()
    {
        var tree = new Variable("tree");
        var log = new Variable("log");
        var oak3 = Constant.Of("oak3");
        // {?log ↦ ?tree, ?tree ↦ oak3}
        var substitution = Substitution.Empty.Bind(log, tree).Bind(tree, oak3);
        var fact = new Fact("at", log, tree);

        var applied = substitution.Apply(fact);

        Assert.Equal(new Fact("at", oak3, oak3), applied);
    }

    [Fact]
    public void Apply_OnFact_LeavesUnboundArgumentsUntouched()
    {
        var agent = Constant.Of("agent");
        var place = new Variable("place");
        var fact = new Fact("at", agent, place);

        var applied = Substitution.Empty.Apply(fact);

        Assert.Equal(fact, applied);
        Assert.Same(place, applied.Arguments[1]);
    }

    [Fact]
    public void Apply_OnPartiallyBoundFact_SubstitutesOnlyBoundArguments()
    {
        var agent = Constant.Of("agent");
        var place = new Variable("place");
        var camp = Constant.Of("camp");
        var substitution = Substitution.Empty.Bind(place, camp);
        var fact = new Fact("at", agent, place);

        var applied = substitution.Apply(fact);

        Assert.Equal(new Fact("at", agent, camp), applied);
    }

    [Fact]
    public void Apply_OnAlreadyGroundFact_ReturnsSameInstance()
    {
        var ground = new GroundFact("mature", Constant.Of("oak3"));

        Assert.Same(ground, Substitution.Empty.Apply(ground));
    }

    [Fact]
    public void Apply_OnFactWithNoApplicableBindings_ReturnsSameInstance()
    {
        var fact = new Fact("mature", new Variable("tree"));

        Assert.Same(fact, Substitution.Empty.Apply(fact));
    }

    [Fact]
    public void Bind_ReturnsNewInstance_LeavingParentUnchanged()
    {
        var x = new Variable("x");
        var oak3 = Constant.Of("oak3");
        var parent = Substitution.Empty;

        var extended = parent.Bind(x, oak3);

        Assert.Equal(0, parent.Count);
        Assert.Equal(1, extended.Count);
        Assert.Same(x, parent.Walk(x));
        Assert.Same(oak3, extended.Walk(x));
    }

    [Fact]
    public void Bind_OnAnAlreadyExtendedSubstitution_LeavesTheIntermediateValueUnchanged()
    {
        var x = new Variable("x");
        var y = new Variable("y");
        var oak3 = Constant.Of("oak3");
        var birch7 = Constant.Of("birch7");

        var withX = Substitution.Empty.Bind(x, oak3);
        var withXAndY = withX.Bind(y, birch7);

        Assert.Equal(1, withX.Count);
        Assert.Equal(2, withXAndY.Count);
        Assert.False(withX.TryGetBinding(y, out _));
    }

    [Fact]
    public void TryGetBinding_OnBoundVariable_ReturnsTrueWithTheDirectBinding()
    {
        var x = new Variable("x");
        var y = new Variable("y");
        var substitution = Substitution.Empty.Bind(x, y);

        var found = substitution.TryGetBinding(x, out var term);

        Assert.True(found);
        Assert.Same(y, term);
    }

    [Fact]
    public void TryGetBinding_OnUnboundVariable_ReturnsFalse()
    {
        var found = Substitution.Empty.TryGetBinding(new Variable("x"), out var term);

        Assert.False(found);
        Assert.Null(term);
    }

    [Fact]
    public void SameBindings_AreEqualWithSameHash()
    {
        var x = new Variable("x");
        var oak3 = Constant.Of("oak3");

        var a = Substitution.Empty.Bind(x, oak3);
        var b = Substitution.Empty.Bind(x, oak3);

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.True(a == b);
    }

    [Fact]
    public void SameBindings_InDifferentInsertionOrder_AreEqualWithSameHash()
    {
        var x = new Variable("x");
        var y = new Variable("y");
        var oak3 = Constant.Of("oak3");
        var birch7 = Constant.Of("birch7");

        var a = Substitution.Empty.Bind(x, oak3).Bind(y, birch7);
        var b = Substitution.Empty.Bind(y, birch7).Bind(x, oak3);

        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void DifferentBindings_AreNotEqual()
    {
        var x = new Variable("x");
        var a = Substitution.Empty.Bind(x, Constant.Of("oak3"));
        var b = Substitution.Empty.Bind(x, Constant.Of("birch7"));

        Assert.NotEqual(a, b);
        Assert.True(a != b);
    }

    [Fact]
    public void EmptySubstitutions_AreEqual()
    {
        Assert.Equal(Substitution.Empty, Substitution.Empty);
    }
}