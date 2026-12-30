using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Unification;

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

    // --- Walked-resolution equality (ADR-0006, Epic 13) ---

    [Fact]
    public void DifferentChainShapes_SameResolution_AreEqualWithSameHash()
    {
        var x = new Variable("x");
        var y = new Variable("y");
        var a = Constant.Of("a");

        // Built through the unifier, as the fixture does: the shape is a consequence of order.
        // {?x ↦ ?y, ?y ↦ a}
        var chained = Unifier.Unify(y, a, Unifier.Unify(x, y, Substitution.Empty)!)!;
        // {?x ↦ a, ?y ↦ a}
        var direct = Unifier.Unify(x, y, Unifier.Unify(y, a, Substitution.Empty)!)!;

        Assert.Equal(chained, direct);
        Assert.Equal(chained.GetHashCode(), direct.GetHashCode());
        Assert.True(chained == direct);
    }

    [Fact]
    public void ChainsEndingInDifferentUnboundVariables_AreNotEqual()
    {
        var x = new Variable("x");

        var toY = Substitution.Empty.Bind(x, new Variable("y"));
        var toZ = Substitution.Empty.Bind(x, new Variable("z"));

        Assert.NotEqual(toY, toZ);
        Assert.True(toY != toZ);
    }

    [Fact]
    public void BoundVariable_VersusEmpty_AreNotEqual()
    {
        var bound = Substitution.Empty.Bind(new Variable("x"), new Variable("y"));

        Assert.NotEqual(bound, Substitution.Empty);
        Assert.NotEqual(Substitution.Empty, bound);
    }

    [Fact]
    public void DifferentVariableSets_AreNotEqual()
    {
        var a = Constant.Of("a");

        var bindsX = Substitution.Empty.Bind(new Variable("x"), a);
        var bindsY = Substitution.Empty.Bind(new Variable("y"), a);

        Assert.NotEqual(bindsX, bindsY);
    }

    [Fact]
    public void AboveTheMemoizationThreshold_SingleChainAndDirectBindings_AreEqualWithSameHash()
    {
        var (chain, direct) = BuildLongShapes(length: 40, terminal: Constant.Of("a"));

        Assert.Equal(chain, direct);
        Assert.Equal(direct, chain);
        Assert.Equal(chain.GetHashCode(), direct.GetHashCode());
    }

    [Fact]
    public void AboveTheMemoizationThreshold_DifferingOnlyAtTheLastFrame_AreNotEqual()
    {
        var (chainToA, _) = BuildLongShapes(length: 40, terminal: Constant.Of("a"));
        var (chainToB, _) = BuildLongShapes(length: 40, terminal: Constant.Of("b"));

        // Identical chains except ?v39's own binding, yet every one of the forty keys resolves to a
        // on one side and b on the other — the memoized pass must see the difference through the
        // shared prefix.
        Assert.NotEqual(chainToA, chainToB);
        Assert.NotEqual(chainToB, chainToA);
    }

    /// <summary>
    /// Builds the two shapes the fixture's <c>long-chain-different-shapes</c> case uses, at a size
    /// above <c>Substitution.ResolutionCacheThreshold</c> so both take the memoized path: one side
    /// the single chain <c>?v0 ↦ ?v1 ↦ … ↦ terminal</c>, the other every <c>?vi ↦ terminal</c>.
    /// </summary>
    private static (Substitution Chain, Substitution Direct) BuildLongShapes(int length, Constant terminal)
    {
        var variables = Enumerable.Range(0, length).Select(static i => new Variable($"v{i}")).ToArray();

        var chain = Substitution.Empty;
        var direct = Substitution.Empty;
        for (var i = 0; i < length; i++)
        {
            chain = chain.Bind(variables[i], i + 1 < length ? variables[i + 1] : terminal);
            direct = direct.Bind(variables[i], terminal);
        }

        return (chain, direct);
    }
}