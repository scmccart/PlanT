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
}