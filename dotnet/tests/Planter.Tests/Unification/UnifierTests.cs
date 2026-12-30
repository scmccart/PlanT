using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Unification;

public class UnifierTests
{
    // Mirrors the "Worked Examples" table in docs/reference/unification.md exactly, row for row.
    // The `?x` vs `f(?x)` occurs-check row is inapplicable: a fact can never appear as a term
    // argument in this model (Fact is not a Term), so the situation the row guards against cannot
    // be constructed.
    public static IEnumerable<object?[]> TermWorkedExamples()
    {
        var tree = new Variable("tree");
        var x = new Variable("x");
        var y = new Variable("y");

        yield return [Constant.Of("oak3"), Constant.Of("oak3"), Substitution.Empty];
        yield return [Constant.Of("oak3"), Constant.Of("birch7"), null];
        yield return [tree, Constant.Of("oak3"), Substitution.Empty.Bind(tree, Constant.Of("oak3"))];
        yield return [x, y, Substitution.Empty.Bind(x, y)];
    }

    [Theory]
    [MemberData(nameof(TermWorkedExamples))]
    public void Unify_Term_WorkedExamples(Term a, Term b, Substitution? expected)
    {
        var result = Unifier.Unify(a, b, Substitution.Empty);

        Assert.Equal(expected, result);

        if (result is not null)
        {
            // The definitional post-condition: a successful unifier makes both sides identical.
            Assert.Equal(result.Apply(a), result.Apply(b));
        }
    }

    public static IEnumerable<object?[]> FactWorkedExamples()
    {
        var tree = new Variable("tree");
        var x = new Variable("x");
        var who = new Variable("who");
        var item = new Variable("item");

        yield return
        [
            new Fact("mature", tree), new Fact("mature", Constant.Of("oak3")),
            Substitution.Empty.Bind(tree, Constant.Of("oak3")),
        ];
        yield return [new Fact("mature", tree), new Fact("sapling", Constant.Of("oak3")), null];
        yield return
        [
            new Fact("at", x, x), new Fact("at", Constant.Of("axe1"), Constant.Of("shed")), null,
        ];
        yield return
        [
            new Fact("holds", who, item), new Fact("holds", Constant.Of("agent"), Constant.Of("axe1")),
            Substitution.Empty.Bind(who, Constant.Of("agent")).Bind(item, Constant.Of("axe1")),
        ];
    }

    [Theory]
    [MemberData(nameof(FactWorkedExamples))]
    public void Unify_Fact_WorkedExamples(Fact a, Fact b, Substitution? expected)
    {
        var result = Unifier.Unify(a, b, Substitution.Empty);

        Assert.Equal(expected, result);

        if (result is not null)
        {
            Assert.Equal(result.Apply(a), result.Apply(b));
        }
    }

    // --- Silent-wrong-answer failure modes (design's failure-mode table) ---
    // Standardize-apart (Renaming, Task 6) is out of scope here; Task 7 consolidates it.

    [Fact]
    public void Unify_RepeatedVariableAgainstDifferentConstants_FailsBecauseSubstitutionIsThreaded()
    {
        // at(?x, ?x) vs at(axe1, shed): binding ?x to axe1 on the first argument must be respected
        // (not silently ignored) when the second argument is compared.
        var x = new Variable("x");

        var result = Unifier.Unify(
            new Fact("at", x, x),
            new Fact("at", Constant.Of("axe1"), Constant.Of("shed")),
            Substitution.Empty);

        Assert.Null(result);
    }

    [Fact]
    public void Unify_RepeatedVariableAgainstSameConstant_SucceedsWithSingleBinding()
    {
        var x = new Variable("x");

        var result = Unifier.Unify(
            new Fact("at", x, x),
            new Fact("at", Constant.Of("axe1"), Constant.Of("axe1")),
            Substitution.Empty);

        Assert.Equal(Substitution.Empty.Bind(x, Constant.Of("axe1")), result);
    }

    [Fact]
    public void Unify_VariableWithVariable_YieldsMostGeneralUnifier_NotOverCommitted()
    {
        // p(?x, ?y) vs p(?y, ?z): the MGU binds var-to-var only ({?x↦?y, ?y↦?z}); a unifier that
        // committed everything to a ground constant would be valid but not most general.
        var x = new Variable("x");
        var y = new Variable("y");
        var z = new Variable("z");

        var result = Unifier.Unify(new Fact("p", x, y), new Fact("p", y, z), Substitution.Empty);

        Assert.Equal(Substitution.Empty.Bind(x, y).Bind(y, z), result);
        Assert.True(result!.TryGetBinding(x, out var xBinding));
        Assert.IsType<Variable>(xBinding);
        Assert.False(result.TryGetBinding(z, out _));
    }

    [Fact]
    public void Unify_AgainstVariableBoundThroughChain_SucceedsWhenChainEndMatches()
    {
        var x = new Variable("x");
        var y = new Variable("y");
        var oak3 = Constant.Of("oak3");
        // {?x ↦ ?y, ?y ↦ oak3}: ?x's chain end is oak3.
        var substitution = Substitution.Empty.Bind(x, y).Bind(y, oak3);

        var result = Unifier.Unify(x, oak3, substitution);

        Assert.Same(substitution, result);
    }

    [Fact]
    public void Unify_AgainstVariableBoundThroughChain_FailsWhenChainEndDiffers()
    {
        var x = new Variable("x");
        var y = new Variable("y");
        var substitution = Substitution.Empty.Bind(x, y).Bind(y, Constant.Of("oak3"));

        var result = Unifier.Unify(x, Constant.Of("birch7"), substitution);

        Assert.Null(result);
    }

    [Fact]
    public void Unify_UnderNonEmptyIncomingSubstitution_FailsWhenExtensionContradictsExistingBinding()
    {
        // mature(?tree) vs mature(birch7) under {?tree ↦ oak3}: the incoming binding must not be
        // silently overridden or ignored.
        var tree = new Variable("tree");
        var incoming = Substitution.Empty.Bind(tree, Constant.Of("oak3"));

        var result = Unifier.Unify(new Fact("mature", tree), new Fact("mature", Constant.Of("birch7")), incoming);

        Assert.Null(result);
        Assert.Equal(1, incoming.Count);
    }

    [Fact]
    public void Unify_UnderNonEmptyIncomingSubstitution_ExtendsWithoutMutatingInput()
    {
        var tree = new Variable("tree");
        var who = new Variable("who");
        var incoming = Substitution.Empty.Bind(tree, Constant.Of("oak3"));

        var result = Unifier.Unify(
            new Fact("holds", who, tree),
            new Fact("holds", Constant.Of("agent"), Constant.Of("oak3")),
            incoming);

        Assert.Equal(
            Substitution.Empty.Bind(tree, Constant.Of("oak3")).Bind(who, Constant.Of("agent")),
            result);
        Assert.Equal(1, incoming.Count);
        Assert.False(incoming.TryGetBinding(who, out _));
    }

    [Fact]
    public void Unify_VariableVariableThenReversed_TerminatesWithoutIntroducingACycle()
    {
        var x = new Variable("x");
        var y = new Variable("y");

        var afterFirst = Unifier.Unify(x, y, Substitution.Empty);
        Assert.NotNull(afterFirst);

        var afterSecond = Unifier.Unify(y, x, afterFirst!);

        Assert.NotNull(afterSecond);
        Assert.Equal(afterFirst, afterSecond);
        Assert.Equal(1, afterSecond!.Count);
        // Walkable: both sides dereference to the same term, no infinite chain.
        Assert.Equal(afterSecond.Walk(x), afterSecond.Walk(y));
    }

    // --- Additional failure cases (design testing approach: functor, arity, constant clash) ---

    [Fact]
    public void Unify_Facts_DifferentArity_Fails()
    {
        var result = Unifier.Unify(
            new Fact("at", Constant.Of("agent")),
            new Fact("at", Constant.Of("agent"), Constant.Of("camp")),
            Substitution.Empty);

        Assert.Null(result);
    }

    [Fact]
    public void Unify_CrossTypeConstants_NeverUnify()
    {
        Assert.Null(Unifier.Unify(Constant.Of(1L), Constant.Of(1.0), Substitution.Empty));
        Assert.Null(Unifier.Unify(Constant.Of(1L), Constant.Of("1"), Substitution.Empty));
        Assert.Null(Unifier.Unify(Constant.Of(1.0), Constant.Of("1"), Substitution.Empty));
    }

    [Fact]
    public void Unify_SameFact_SucceedsWithNoNewBindings()
    {
        var fact = new Fact("mature", Constant.Of("oak3"));

        var result = Unifier.Unify(fact, new Fact("mature", Constant.Of("oak3")), Substitution.Empty);

        Assert.Same(Substitution.Empty, result);
    }
}