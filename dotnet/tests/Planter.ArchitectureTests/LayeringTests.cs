using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;

using Xunit;

using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Planter.ArchitectureTests;

/// <summary>
/// Machine-checked layering per ADR-0001 and the Epic 01 design: <c>Planter.Terms</c> and
/// <c>Planter.Unification</c> are the bottom of the stack and must depend on no higher
/// <c>Planter.*</c> namespace. There is no higher namespace yet — these rules exist precisely so
/// that a forward dependency introduced by a later epic (e.g. a fact-store type creeping back
/// into <c>Planter.Terms</c>) fails the build instead of drifting in silently. Later epics add
/// their own namespaces to this same ruleset.
/// </summary>
/// <remarks>
/// Epic 03 adds the ruleset's first **peer tier**: <c>Planter.Operators</c> and <c>Planter.Goals</c>
/// sit at the same rank above <c>Planter.States</c> — each may depend on <c>Planter.Terms</c>,
/// <c>Planter.Unification</c>, <c>Planter.States</c>, and the root <c>Planter</c> namespace (e.g.
/// <c>Result</c>), but not on each other. The negative-lookahead regexes below only ever match a
/// sub-namespace (they require a literal <c>.</c> immediately after <c>Planter</c>), so a type in
/// the bare root namespace — where <c>Result</c> lives — never matches and is implicitly
/// depend-on-able from every tier without needing its own exception listed.
/// <para>
/// Epic 04 adds the top two tiers: <c>Planter.Plans</c> depends on everything below it (Terms,
/// Unification, States, Operators, Goals); <c>Planter.Planning</c> depends on all of those plus
/// <c>Planter.Plans</c>. Nothing depends on <c>Planter.Planning</c> — it is the top of the stack, so
/// that direction is checked the opposite way round (every OTHER namespace must not depend on it)
/// rather than via a same-shaped negative-lookahead exception list.
/// </para>
/// <para>
/// Epic 08 adds the storage packages as a separate, sibling dependency graph rather than another
/// tier of the core stack (ADR-0003, docs/adr/0003-pure-core-package-imperative-shell-packages.md):
/// <c>Planter.Storage</c> (the port) and <c>Planter.Storage.Files</c> (the file-system adapter) load
/// into the same <see cref="Architecture"/> fixture so their rules can be checked against the very
/// same dependency graph as the core layering above, rather than a second fixture that could drift
/// out of sync. Three rules: the core (every namespace above) never references either storage
/// package; the adapter may depend on the port, never the reverse; and the port itself never
/// depends on OS-touching IO types — see <see cref="Storage_NeverDependsOnOsTouchingIoTypes"/>'s
/// remarks for why that check targets specific BCL types rather than the whole
/// <c>System.IO</c> namespace.
/// </para>
/// <para>
/// The <c>domain-language</c> change adds <c>Planter.Language</c> as a fourth layer above the
/// planner (ADR-0011): it may depend on everything in the core, including <c>Planter.Planning</c>,
/// and nothing depends on it.
/// </para>
/// <para>
/// ADR-0021 adds <c>Planter.Numbers</c>, the comparisons, sums and arithmetic of the design's
/// "Numbers". It depends only on <c>Planter.Terms</c> and <c>Planter.Unification</c>, and sits below the
/// peer tier because both operators and goals compare numbers.
/// </para>
/// </remarks>
public class LayeringTests
{
    private static readonly Architecture Architecture = new ArchLoader()
        .LoadAssemblies(
            typeof(Planter.Terms.Term).Assembly,
            typeof(Planter.Storage.IStateStore).Assembly,
            typeof(Planter.Storage.Files.FileStateStore).Assembly)
        .Build();

    [Fact]
    public void Terms_DoesNotDependOnAnyOtherPlanterNamespace()
    {
        var rule = Types().That().ResideInNamespace("Planter.Terms")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^Planter\.(?!Terms(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Unification_OnlyDependsOnTermsAmongPlanterNamespaces()
    {
        var rule = Types().That().ResideInNamespace("Planter.Unification")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^Planter\.(?!Terms(\.|$)|Unification(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Numbers_OnlyDependsOnTermsAndUnificationAmongPlanterNamespaces()
    {
        var rule = Types().That().ResideInNamespace("Planter.Numbers")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^Planter\.(?!Numbers(\.|$)|Terms(\.|$)|Unification(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void States_OnlyDependsOnTermsAndUnificationAmongPlanterNamespaces()
    {
        var rule = Types().That().ResideInNamespace("Planter.States")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^Planter\.(?!States(\.|$)|Terms(\.|$)|Unification(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void TermsAndUnification_DoNotDependOnStates()
    {
        var rule = Types().That().ResideInNamespaceMatching(@"^Planter\.(Terms|Unification)(\.|$)")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("Planter.States");

        rule.Check(Architecture);
    }

    [Fact]
    public void Operators_OnlyDependsOnTermsUnificationAndStatesAmongPlanterNamespaces()
    {
        var rule = Types().That().ResideInNamespace("Planter.Operators")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^Planter\.(?!Operators(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Numbers(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Goals_OnlyDependsOnTermsUnificationAndStatesAmongPlanterNamespaces()
    {
        var rule = Types().That().ResideInNamespace("Planter.Goals")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^Planter\.(?!Goals(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Numbers(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void OperatorsAndGoals_ArePeerTiers_AndDoNotDependOnEachOtherInEitherDirection()
    {
        var operatorsDoNotDependOnGoals = Types().That().ResideInNamespace("Planter.Operators")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("Planter.Goals");
        var goalsDoNotDependOnOperators = Types().That().ResideInNamespace("Planter.Goals")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("Planter.Operators");

        operatorsDoNotDependOnGoals.Check(Architecture);
        goalsDoNotDependOnOperators.Check(Architecture);
    }

    [Fact]
    public void Plans_OnlyDependsOnTermsUnificationStatesOperatorsAndGoalsAmongPlanterNamespaces()
    {
        var rule = Types().That().ResideInNamespace("Planter.Plans")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(
                @"^Planter\.(?!Plans(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Operators(\.|$)|Goals(\.|$)|Numbers(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Planning_OnlyDependsOnEveryLowerTierIncludingPlans()
    {
        var rule = Types().That().ResideInNamespace("Planter.Planning")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(
                @"^Planter\.(?!Planning(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Operators(\.|$)|Goals(\.|$)|Plans(\.|$)|Numbers(\.|$)).*");

        rule.Check(Architecture);
    }

    /// <summary>
    /// <c>Planter.Planning</c> is the top of the planning stack: nothing below it, and nothing in
    /// any other namespace except the language layer above it, depends on it. The
    /// <c>domain-language</c> change put <c>Planter.Language</c> above the planner (its writer orders
    /// facts by the planner's canonical condition order), so that one namespace is exempt.
    /// </summary>
    [Fact]
    public void Planning_IsTheTopOfThePlanningStack_OnlyTheLanguageLayerDependsOnIt()
    {
        // The planner is Planter.Planning and the namespaces under it.
        const string planner = @"^Planter\.Planning(\.|$)";
        var rule = Types().That().DoNotResideInNamespaceMatching(planner)
            .And().DoNotResideInNamespace("Planter.Language")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(planner);

        rule.Check(Architecture);
    }

    /// <summary>
    /// The <c>domain-language</c> change (ADR-0011, docs/designs/language.md): <c>Planter.Language</c>
    /// is the layer above the planner. It may depend on every namespace of the core, and no other
    /// namespace — in the core or in either storage package — may depend on it, so removing the
    /// language would leave every lower layer compiling unchanged.
    /// </summary>
    [Fact]
    public void Language_IsTheTopOfTheStack_NothingElseDependsOnIt()
    {
        var rule = Types().That().DoNotResideInNamespace("Planter.Language")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("Planter.Language");

        rule.Check(Architecture);
    }

    /// <summary>
    /// The language layer is pure (ADR-0003, docs/designs/language.md): loading takes text and
    /// writing returns text, so it never touches an OS-backed IO type — reading or saving a
    /// <c>.plant</c> file is the host's job. (That it never depends on either storage package is
    /// already <see cref="PlanterCore_NeverDependsOnEitherStoragePackage"/>.)
    /// </summary>
    [Fact]
    public void Language_NeverDependsOnOsTouchingIoTypes()
    {
        var rule = Types().That().ResideInNamespace("Planter.Language")
            .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(OsTouchingIoTypes);

        rule.Check(Architecture);
    }

    // The BCL types an over-broad "System.IO" rule would forbid but that carry no OS resource at
    // all: verified empirically (see this task's report) that Planter.Storage.StateSerializer
    // depends on System.IO.MemoryStream purely as an in-memory byte buffer for the JSON writer,
    // with no file handle, no disk access, nothing environmental - exactly the kind of "pure
    // computation" ADR-0003 permits in the core/port. A rule that forbade the whole System.IO
    // namespace would false-positive on that legitimate usage, so this list names only the
    // concrete OS-touching surface instead.
    private const string OsTouchingIoTypes =
        @"^System\.IO\.(File|Directory|FileStream|FileStreamOptions|FileInfo|DirectoryInfo|FileSystemWatcher|DriveInfo|FileSystemInfo)$";

    /// <summary>
    /// Epic 08: nothing in the core <c>Planter</c> package may depend on either storage package
    /// (ADR-0003) - a host that only plans in memory should never pull in IO-shaped code by
    /// transitively referencing it from the core.
    /// </summary>
    [Fact]
    public void PlanterCore_NeverDependsOnEitherStoragePackage()
    {
        var rule = Types().That()
            .ResideInNamespaceMatching(@"^Planter$|^Planter\.(?!Storage(\.|$)).*")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^Planter\.Storage(\.|$)");

        rule.Check(Architecture);
    }

    /// <summary>
    /// Epic 08: the adapter (<c>Planter.Storage.Files</c>) may depend on the port
    /// (<c>Planter.Storage</c>) - that is the whole point - but never the reverse; the port must stay
    /// usable by a host that references only it, with no adapter pulled in transitively.
    /// </summary>
    [Fact]
    public void Storage_NeverDependsOnStorageFiles()
    {
        var rule = Types().That().ResideInNamespace("Planter.Storage")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("Planter.Storage.Files");

        rule.Check(Architecture);
    }

    /// <summary>
    /// Epic 08: the port package (<c>Planter.Storage</c>, including <c>StateSerializer</c> and
    /// <c>InMemoryStateStore</c>) stays IO-free - only <c>Planter.Storage.Files</c> touches the file
    /// system. This checks against a named list of OS-touching BCL types
    /// (<see cref="OsTouchingIoTypes"/>) rather than the whole <c>System.IO</c> namespace: an
    /// earlier version of this rule checked the whole namespace and failed against
    /// <c>StateSerializer</c>'s legitimate use of <see cref="System.IO.MemoryStream"/> (an in-memory
    /// byte buffer with no OS handle) - the namespace is a BCL grouping convention, not itself an
    /// IO boundary, so the rule targets the concrete file/directory-handle types that are the
    /// actual boundary.
    /// </summary>
    [Fact]
    public void Storage_NeverDependsOnOsTouchingIoTypes()
    {
        var rule = Types().That().ResideInNamespace("Planter.Storage")
            .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(OsTouchingIoTypes);

        rule.Check(Architecture);
    }
}