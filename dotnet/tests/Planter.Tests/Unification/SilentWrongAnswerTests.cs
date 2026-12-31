using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Unification;

/// <summary>
/// One named test per silent-wrong-answer failure mode from
/// docs/reference/unification.md#practical-considerations, cross-referenced against the design's
/// failure-mode table (openspec/changes/archive/2026-07-07-unification-engine/design.md, "Testing Approach"). This is
/// the epic's explicit acceptance criterion (Epic 01, Task 7): a single, self-contained place that
/// names every mode, even where an equivalent scenario already exists elsewhere in the suite (the
/// pre-existing test is cross-referenced in each case below).
/// </summary>
public class SilentWrongAnswerTests
{
    [Fact]
    public void SubstitutionNotThreadedAcrossArguments_WouldWronglyUnify_ButThreadingCatchesIt()
    {
        // Design row "Substitution not threaded across arguments": at(?x, ?x) vs at(axe1, shed).
        // If the binding made while unifying the first argument were not threaded into the
        // comparison of the second, this would wrongly succeed with two independent bindings for
        // ?x instead of failing. Also covered by
        // UnifierTests.Unify_RepeatedVariableAgainstDifferentConstants_FailsBecauseSubstitutionIsThreaded.
        var x = new Variable("x");

        var result = Unifier.Unify(
            new Fact("at", x, x),
            new Fact("at", Constant.Of("axe1"), Constant.Of("shed")),
            Substitution.Empty);

        Assert.Null(result);
    }

    [Fact]
    public void OverCommitment_UnifierReturnsTheMostGeneralUnifier_NotAnOverCommittedOne()
    {
        // Design row "Over-commitment (not most general)": p(?x, ?y) vs p(?y, ?z) has both an MGU
        // ({?x↦?y, ?y↦?z}) and an over-committed unifier that binds everything to some ground
        // constant. An algorithm that over-commits would still "succeed" here but silently
        // discard plans only reachable through the more general form. Also covered by
        // UnifierTests.Unify_VariableWithVariable_YieldsMostGeneralUnifier_NotOverCommitted.
        var x = new Variable("x");
        var y = new Variable("y");
        var z = new Variable("z");

        var result = Unifier.Unify(new Fact("p", x, y), new Fact("p", y, z), Substitution.Empty);

        Assert.NotNull(result);
        Assert.True(result!.TryGetBinding(x, out var xBinding));
        Assert.IsType<Variable>(xBinding);
        Assert.False(result.TryGetBinding(z, out _));
    }

    [Fact]
    public void UnwalkedBindingChains_ApplyFollowsTheChainToItsEnd_NotJustOneHop()
    {
        // Design row "Binding chains not walked": under {?x↦?y, ?y↦oak3}, Apply(?x) must reach
        // oak3, not stop at ?y. A single-hop dereference would silently leave a variable in the
        // output where a constant was expected. Also covered by
        // UnifierTests.Unify_AgainstVariableBoundThroughChain_SucceedsWhenChainEndMatches.
        var x = new Variable("x");
        var y = new Variable("y");
        var oak3 = Constant.Of("oak3");
        var substitution = Substitution.Empty.Bind(x, y).Bind(y, oak3);

        Assert.Equal(oak3, substitution.Apply(x));
    }

    [Fact]
    public void ExtensionIgnored_IncomingBindingConstrainsTheResult_NotJustTheNewOnes()
    {
        // Design row "Extension ignored": mature(?tree) vs mature(birch7) under an incoming
        // {?tree↦oak3} must fail, not silently rebind ?tree or treat it as fresh because the
        // incoming substitution was ignored. Also covered by
        // UnifierTests.Unify_UnderNonEmptyIncomingSubstitution_FailsWhenExtensionContradictsExistingBinding.
        var tree = new Variable("tree");
        var incoming = Substitution.Empty.Bind(tree, Constant.Of("oak3"));

        var result = Unifier.Unify(
            new Fact("mature", tree), new Fact("mature", Constant.Of("birch7")), incoming);

        Assert.Null(result);
    }

    [Fact]
    public void StandardizeApartSkipped_TwoCopiesOfTheSamePatternShareNoVariables()
    {
        // Design row "Standardize-apart skipped": two independent renamings of the same pattern
        // must be variable-disjoint; binding one copy must not silently constrain the other,
        // which is exactly what happens if standardize-apart is skipped and the same schema is
        // reused verbatim across two plan steps. Also covered by
        // RenamingTests.TwoInstances_RenamingTheSamePattern_ShareNoVariables.
        var tree = new Variable("tree");
        var pattern = new Fact("mature", tree);

        var copyA = Renaming.CreateFresh().Apply(pattern);
        var copyB = Renaming.CreateFresh().Apply(pattern);

        var boundOnA = Unifier.Unify(copyA, new Fact("mature", Constant.Of("oak3")), Substitution.Empty);

        Assert.NotNull(boundOnA);
        Assert.False(boundOnA!.TryGetBinding((Variable)copyB.Arguments[0], out _));
    }

    [Fact]
    public void VariableVariableCycle_UnifyingBothDirectionsTerminatesWithoutAnInfiniteChain()
    {
        // Design row "Variable-variable cycle": unify(?x, ?y) then unify(?y, ?x) must terminate
        // and leave a walkable substitution, not build the cycle {?x↦?y, ?y↦?x} that
        // walk-before-bind is specifically meant to prevent. Also covered by
        // UnifierTests.Unify_VariableVariableThenReversed_TerminatesWithoutIntroducingACycle.
        var x = new Variable("x");
        var y = new Variable("y");

        var afterFirst = Unifier.Unify(x, y, Substitution.Empty);
        var afterSecond = Unifier.Unify(y, x, afterFirst!);

        Assert.NotNull(afterSecond);
        Assert.Equal(afterSecond!.Walk(x), afterSecond.Walk(y));
    }
}