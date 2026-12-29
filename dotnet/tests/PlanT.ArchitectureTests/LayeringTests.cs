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
/// <para>
/// Epic 08 adds the storage packages as a separate, sibling dependency graph rather than another
/// tier of the core stack (ADR-0003, docs/adr/0003-pure-core-package-imperative-shell-packages.md):
/// <c>PlanT.Storage</c> (the port) and <c>PlanT.Storage.Files</c> (the file-system adapter) load
/// into the same <see cref="Architecture"/> fixture so their rules can be checked against the very
/// same dependency graph as the core layering above, rather than a second fixture that could drift
/// out of sync. Three rules: the core (every namespace above) never references either storage
/// package; the adapter may depend on the port, never the reverse; and the port itself never
/// depends on OS-touching IO types — see <see cref="Storage_NeverDependsOnOsTouchingIoTypes"/>'s
/// remarks for why that check targets specific BCL types rather than the whole
/// <c>System.IO</c> namespace.
/// </para>
/// <para>
/// The <c>domain-language</c> change adds <c>PlanT.Language</c> as a fourth layer above the
/// planner (ADR-0011): it may depend on everything in the core, including <c>PlanT.Planning</c>,
/// and nothing depends on it.
/// </para>
/// <para>
/// ADR-0021 adds <c>PlanT.Numbers</c>, the comparisons, sums and arithmetic of the design's
/// "Numbers". It depends only on <c>PlanT.Terms</c> and <c>PlanT.Unification</c>, and sits below the
/// peer tier because both operators and goals compare numbers.
/// </para>
/// </remarks>
public class LayeringTests
{
    private static readonly Architecture Architecture = new ArchLoader()
        .LoadAssemblies(
            typeof(PlanT.Terms.Term).Assembly,
            typeof(PlanT.Storage.IStateStore).Assembly,
            typeof(PlanT.Storage.Files.FileStateStore).Assembly)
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
    public void Numbers_OnlyDependsOnTermsAndUnificationAmongPlanTNamespaces()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Numbers")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^PlanT\.(?!Numbers(\.|$)|Terms(\.|$)|Unification(\.|$)).*");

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
            .ResideInNamespaceMatching(@"^PlanT\.(?!Operators(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Numbers(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Goals_OnlyDependsOnTermsUnificationAndStatesAmongPlanTNamespaces()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Goals")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^PlanT\.(?!Goals(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Numbers(\.|$)).*");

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
                @"^PlanT\.(?!Plans(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Operators(\.|$)|Goals(\.|$)|Numbers(\.|$)).*");

        rule.Check(Architecture);
    }

    [Fact]
    public void Planning_OnlyDependsOnEveryLowerTierIncludingPlans()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Planning")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(
                @"^PlanT\.(?!Planning(\.|$)|Terms(\.|$)|Unification(\.|$)|States(\.|$)|Operators(\.|$)|Goals(\.|$)|Plans(\.|$)|Numbers(\.|$)).*");

        rule.Check(Architecture);
    }

    /// <summary>
    /// <c>PlanT.Planning</c> is the top of the planning stack: nothing below it, and nothing in
    /// any other namespace except the language layer above it, depends on it. The
    /// <c>domain-language</c> change put <c>PlanT.Language</c> above the planner (its writer orders
    /// facts by the planner's canonical condition order), so that one namespace is exempt.
    /// </summary>
    [Fact]
    public void Planning_IsTheTopOfThePlanningStack_OnlyTheLanguageLayerDependsOnIt()
    {
        // The planner is PlanT.Planning and the namespaces under it.
        const string planner = @"^PlanT\.Planning(\.|$)";
        var rule = Types().That().DoNotResideInNamespaceMatching(planner)
            .And().DoNotResideInNamespace("PlanT.Language")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(planner);

        rule.Check(Architecture);
    }

    /// <summary>
    /// The <c>domain-language</c> change (ADR-0011, docs/designs/language.md): <c>PlanT.Language</c>
    /// is the layer above the planner. It may depend on every namespace of the core, and no other
    /// namespace — in the core or in either storage package — may depend on it, so removing the
    /// language would leave every lower layer compiling unchanged.
    /// </summary>
    [Fact]
    public void Language_IsTheTopOfTheStack_NothingElseDependsOnIt()
    {
        var rule = Types().That().DoNotResideInNamespace("PlanT.Language")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("PlanT.Language");

        rule.Check(Architecture);
    }

    /// <summary>
    /// The language layer is pure (ADR-0003, docs/designs/language.md): loading takes text and
    /// writing returns text, so it never touches an OS-backed IO type — reading or saving a
    /// <c>.plant</c> file is the host's job. (That it never depends on either storage package is
    /// already <see cref="PlanTCore_NeverDependsOnEitherStoragePackage"/>.)
    /// </summary>
    [Fact]
    public void Language_NeverDependsOnOsTouchingIoTypes()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Language")
            .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(OsTouchingIoTypes);

        rule.Check(Architecture);
    }

    // The BCL types an over-broad "System.IO" rule would forbid but that carry no OS resource at
    // all: verified empirically (see this task's report) that PlanT.Storage.StateSerializer
    // depends on System.IO.MemoryStream purely as an in-memory byte buffer for the JSON writer,
    // with no file handle, no disk access, nothing environmental - exactly the kind of "pure
    // computation" ADR-0003 permits in the core/port. A rule that forbade the whole System.IO
    // namespace would false-positive on that legitimate usage, so this list names only the
    // concrete OS-touching surface instead.
    private const string OsTouchingIoTypes =
        @"^System\.IO\.(File|Directory|FileStream|FileStreamOptions|FileInfo|DirectoryInfo|FileSystemWatcher|DriveInfo|FileSystemInfo)$";

    /// <summary>
    /// Epic 08: nothing in the core <c>PlanT</c> package may depend on either storage package
    /// (ADR-0003) - a host that only plans in memory should never pull in IO-shaped code by
    /// transitively referencing it from the core.
    /// </summary>
    [Fact]
    public void PlanTCore_NeverDependsOnEitherStoragePackage()
    {
        var rule = Types().That()
            .ResideInNamespaceMatching(@"^PlanT$|^PlanT\.(?!Storage(\.|$)).*")
            .Should().NotDependOnAnyTypesThat()
            .ResideInNamespaceMatching(@"^PlanT\.Storage(\.|$)");

        rule.Check(Architecture);
    }

    /// <summary>
    /// Epic 08: the adapter (<c>PlanT.Storage.Files</c>) may depend on the port
    /// (<c>PlanT.Storage</c>) - that is the whole point - but never the reverse; the port must stay
    /// usable by a host that references only it, with no adapter pulled in transitively.
    /// </summary>
    [Fact]
    public void Storage_NeverDependsOnStorageFiles()
    {
        var rule = Types().That().ResideInNamespace("PlanT.Storage")
            .Should().NotDependOnAnyTypesThat().ResideInNamespace("PlanT.Storage.Files");

        rule.Check(Architecture);
    }

    /// <summary>
    /// Epic 08: the port package (<c>PlanT.Storage</c>, including <c>StateSerializer</c> and
    /// <c>InMemoryStateStore</c>) stays IO-free - only <c>PlanT.Storage.Files</c> touches the file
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
        var rule = Types().That().ResideInNamespace("PlanT.Storage")
            .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(OsTouchingIoTypes);

        rule.Check(Architecture);
    }
}