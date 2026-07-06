using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;

using Xunit;

using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace PlanT.ArchitectureTests;

/// <summary>
/// Machine-checked layering per ADR-0001 and the Epic 01 design: <c>PlanT.Terms</c> and
/// <c>PlanT.Unification</c> are the bottom of the stack and must depend on no higher
/// <c>PlanT.*</c> namespace. There is no higher namespace yet — these rules exist precisely so
/// that a forward dependency introduced by a later epic (e.g. a fact-store type creeping back
/// into <c>PlanT.Terms</c>) fails the build instead of drifting in silently. Later epics add
/// their own namespaces to this same ruleset.
/// </summary>
/// <remarks>
/// Epic 03 adds the ruleset's first **peer tier**: <c>PlanT.Operators</c> and <c>PlanT.Goals</c>
/// sit at the same rank above <c>PlanT.States</c> — each may depend on <c>PlanT.Terms</c>,
/// <c>PlanT.Unification</c>, <c>PlanT.States</c>, and the root <c>PlanT</c> namespace (e.g.
/// <c>Result</c>), but not on each other. The negative-lookahead regexes below only ever match a
/// sub-namespace (they require a literal <c>.</c> immediately after <c>PlanT</c>), so a type in
/// the bare root namespace — where <c>Result</c> lives — never matches and is implicitly
/// depend-on-able from every tier without needing its own exception listed.
/// <para>
/// Epic 04 adds the top two tiers: <c>PlanT.Plans</c> depends on everything below it (Terms,
/// Unification, States, Operators, Goals); <c>PlanT.Planning</c> depends on all of those plus
/// <c>PlanT.Plans</c>. Nothing depends on <c>PlanT.Planning</c> — it is the top of the stack, so
/// that direction is checked the opposite way round (every OTHER namespace must not depend on it)
/// rather than via a same-shaped negative-lookahead exception list.
/// </para>
/// </remarks>
public class LayeringTests
{
    private static readonly Architecture Architecture = new ArchLoader()
        .LoadAssemblies(typeof(PlanT.Terms.Term).Assembly)
        .Build();

    [Fact]
    public void Terms_DoesNotDependOnAnyOtherPlanTNamespace()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Terms")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^PlanT\.(?!Terms(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Unification_OnlyDependsOnTermsAmongPlanTNamespaces()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Unification")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^PlanT\.(?!Terms(\.|$)|Unification(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void States_OnlyDependsOnTermsAndUnificationAmongPlanTNamespaces()
    {
        var rule = Types().That().ResideInNamespace("PlanT.States")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^PlanT\.(?!States(\.|$)|Terms(\.|$)|Unification(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void TermsAndUnification_DoNotDependOnStates()
    {
        var rule = Types().That().ResideInNamespaceMatching(@"^PlanT\.(Terms|Unification)(\.|$)")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("PlanT.States");

        rule.Check(Architecture);
    }

    [Fact]
    public void Operators_OnlyDependsOnTermsUnificationAndStatesAmongPlanTNamespaces()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Operators")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^PlanT\.(?!Operators(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Goals_OnlyDependsOnTermsUnificationAndStatesAmongPlanTNamespaces()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Goals")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^PlanT\.(?!Goals(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void OperatorsAndGoals_ArePeerTiers_AndDoNotDependOnEachOtherInEitherDirection()
    {
        var operatorsDoNotDependOnGoals = Types().That().ResideInNamespace("PlanT.Operators")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("PlanT.Goals");
        var goalsDoNotDependOnOperators = Types().That().ResideInNamespace("PlanT.Goals")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("PlanT.Operators");

        operatorsDoNotDependOnGoals.Check(Architecture);
        goalsDoNotDependOnOperators.Check(Architecture);
    }

    [Fact]
    public void Plans_OnlyDependsOnTermsUnificationStatesOperatorsAndGoalsAmongPlanTNamespaces()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Plans")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(
                @"^PlanT\.(?!Plans(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Operators(\.|$)|Goals(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Planning_OnlyDependsOnEveryLowerTierIncludingPlans()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Planning")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(
                @"^PlanT\.(?!Planning(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Operators(\.|$)|Goals(\.|$)|Plans(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Planning_IsTheTopOfTheStack_NothingElseDependsOnIt()
    {
        var rule = Types().That().DoNotResideInNamespace("PlanT.Planning")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("PlanT.Planning");

        rule.Check(Architecture);
    }
}