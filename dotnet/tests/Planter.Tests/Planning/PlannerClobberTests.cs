using System.Collections.Immutable;
using System.Linq;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Tests.Fixtures;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// Epic 04 Task 4: the clobber check (openspec/changes/archive/2026-07-07-regressive-planner/design.md decision 4;
/// docs/designs/planner.md's "The Clobber Check"). Each domain here is minimal and purpose-built
/// to isolate one clobber scenario — deliberately separate from <see cref="FirewoodDomain"/>,
/// which has no interference and so cannot exercise pruning at all.
/// </summary>
public class PlannerClobberTests
{
    private static SchemaSet CreateSchemas(params OperatorSchema[] schemas)
    {
        var result = SchemaSet.Create(schemas);
        return result.IsSuccess
            ? result.Value
            : throw new InvalidOperationException(
                $"Test schema set failed validation: {string.Join("; ", result.Error.Select(static e => e.Message))}");
    }

    [Fact]
    public void Plan_DeleteEffectClobbersProtectedCondition_PrunedInFavorOfSoundAlternative()
    {
        // B resolves directly against s0 first (its functor/arity bucket is smaller), so it is
        // PROTECTED by the time A is regressed. AchieveABad is cheaper but deletes B; the clobber
        // check must reject it, leaving AchieveAGood (which needs C, also in s0) as the only route.
        var achieveABad = new OperatorSchema(
            "AchieveABad", parameters: [], preconditions: [], addList: [new Fact("A")], deleteList: [new Fact("B")],
            cost: new StaticCost(new Cost(1)));
        var achieveAGood = new OperatorSchema(
            "AchieveAGood", parameters: [], preconditions: [new Fact("C")], addList: [new Fact("A")], deleteList: [],
            cost: new StaticCost(new Cost(5)));
        var schemas = CreateSchemas(achieveABad, achieveAGood);
        var initialState = State.From([new GroundFact("B"), new GroundFact("C")]);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var result = Planner.Plan(initialState, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var step = Assert.Single(plan.Steps);
        Assert.Equal("AchieveAGood", step.SchemaName);
        PlanAssertions.AssertPlanIsSound(initialState, plan);
    }

    [Fact]
    public void Plan_DeleteEffectClobbersStillOpenCondition_IsPrunedAsTheLastStep()
    {
        // A and B tie on candidate count, so A is preferred while B is still OPEN, not yet
        // protected. AchieveABad is the only schema adding A and it deletes B, so the clobber check
        // must reject it as the last step even though B was never resolved yet: AchieveB,
        // AchieveABad ends without B and must never be returned. That leaves the first pass
        // nothing. The second regresses B as an alternative, which puts AchieveB last (ADR-0020).
        var achieveABad = new OperatorSchema(
            "AchieveABad", parameters: [], preconditions: [], addList: [new Fact("A")], deleteList: [new Fact("B")],
            cost: new StaticCost(new Cost(1)));
        var achieveB = new OperatorSchema(
            "AchieveB", parameters: [], preconditions: [], addList: [new Fact("B")], deleteList: [],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(achieveABad, achieveB);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var firstPass = Planner.Plan(
            State.Empty, schemas, goal, TestOptions.Backward with { Strategy = PlanningStrategy.Backward with { MaxSelectionRevisits = 0 } }, TestContext.Current.CancellationToken);
        var result = Planner.Plan(State.Empty, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.False(firstPass.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, firstPass.Error.Kind);
        Assert.True(result.IsSuccess);
        Assert.Equal(["AchieveABad", "AchieveB"], result.Value.Plan.Steps.Select(static step => step.SchemaName));
    }

    [Fact]
    public void Plan_ConservativeCase_DeleteEffectMerelyUnifiableWithNeededCondition_IsStillPruned()
    {
        // Mirrors corpus/Soundness/clobber-conservative-prune.json (ADR-0009;
        // docs/designs/planner.md's "The Clobber Check", "Violated at resolve"): AchieveDone(?x)'s
        // delete effect tag(?x) has x completely unbound at regress time — no precondition ever
        // constrains its value against the goal. Under the complete check the probe
        // unify(tag(?x), tag(oak3)) merely unifies — it does not force the branch to prune
        // outright — and the search records Nogood(tag(?x), tag(oak3)) and lets the branch
        // survive. But taggable(?x) has exactly one candidate, taggable(oak3), so the only resolve
        // for it binds ?x ↦ oak3, which makes the nogood's two facts identical (tag(oak3) and
        // tag(oak3)) — rule 2 catches this VIOLATION and the child carrying that binding is not
        // pushed. The name is kept (this test still pins the case that used to demonstrate the
        // conservative check's prune-on-unifiable rule) even though the mechanism it now
        // demonstrates is constraint enforcement, not conservatism: the outcome is the same
        // SearchExhausted, but for a different, sounder reason.
        //
        // The precondition taggable(?x) exists solely to make ?x bindable under ADR-0005's
        // bindable-parameter rule and to supply that single forcing resolve — without it,
        // SchemaSet.Create would reject the schema outright (?x appears in no precondition and no
        // add effect) and the test would never reach the clobber check it's meant to pin.
        // taggable(oak3) must stay in the initial state so that precondition is satisfiable: if it
        // weren't, the search would exhaust for that reason alone, and this test would still pass
        // even with the clobber check removed entirely — silently pinning nothing.
        var achieveDone = new OperatorSchema(
            "AchieveDone",
            parameters: [new Variable("x")],
            preconditions: [new Fact("taggable", new Variable("x"))],
            addList: [new Fact("done")],
            deleteList: [new Fact("tag", new Variable("x"))],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(achieveDone);
        var initialState = State.From([
            new GroundFact("tag", Constant.Of("oak3")),
            new GroundFact("taggable", Constant.Of("oak3")),
        ]);
        var goal = Goal.Of(new Fact("done"), new Fact("tag", Constant.Of("oak3")));

        var result = Planner.Plan(initialState, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.False(result.IsSuccess);
        Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
    }

    [Fact]
    public void Plan_ClobberProbe_PrunedBranchBindingsDoNotLeakIntoTheSurvivingBranch()
    {
        // Two schemas each add a *ground* log fact for a different tree, standing in for two
        // candidate bindings of the same open (variable) condition log(?g). Unifying the open
        // condition against SchemaOak's add effect binds ?g ↦ oak3 as part of ITS OWN, entirely
        // separate substitution — but that branch is then pruned (its delete effect clobbers the
        // still-needed tag(oak3)). SchemaBirch's branch starts fresh from the parent node's θ
        // (Unifier.Unify never mutates its input), so if the returned plan's binding is birch7
        // with no trace of oak3 anywhere, the discarded oak3 probe demonstrably never touched it.
        var schemaOak = new OperatorSchema(
            "SchemaOak", parameters: [], preconditions: [],
            addList: [new Fact("log", Constant.Of("oak3"))], deleteList: [new Fact("tag", Constant.Of("oak3"))],
            cost: new StaticCost(new Cost(1)));
        var schemaBirch = new OperatorSchema(
            "SchemaBirch", parameters: [], preconditions: [],
            addList: [new Fact("log", Constant.Of("birch7"))], deleteList: [],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(schemaOak, schemaBirch);
        var initialState = State.From([new GroundFact("tag", Constant.Of("oak3"))]);
        var g = new Variable("g");
        var goal = Goal.Of(new Fact("log", g), new Fact("tag", Constant.Of("oak3")));

        var result = Planner.Plan(initialState, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        var plan = result.Value.Plan;
        var step = Assert.Single(plan.Steps);
        Assert.Equal("SchemaBirch", step.SchemaName);
        Assert.Contains(new GroundFact("log", Constant.Of("birch7")), step.AddList);
        Assert.DoesNotContain(plan.Steps, s => s.SchemaName == "SchemaOak");
        Assert.All(plan.Steps, s => Assert.DoesNotContain(s.AddList, f => f.Arguments.Contains(Constant.Of("oak3"))));
        PlanAssertions.AssertPlanIsSound(initialState, plan);
    }

    [Fact]
    public void Plan_NaivePlannerWouldReturnAClobberedPlan_ClobberCheckPreventsIt()
    {
        // The classic textbook shape: goal {A, B}; the only schema achieving A deletes B; B holds
        // in s0. Without the clobber check a planner would happily return [AchieveA] — sound only
        // by accident of never checking B afterward. With no alternative route to A in this
        // domain, the sole legal outcome is exhaustion; if a plan were returned instead, it would
        // have to be sound (checked here regardless, as the done criterion asks).
        var achieveA = new OperatorSchema(
            "AchieveA", parameters: [], preconditions: [], addList: [new Fact("A")], deleteList: [new Fact("B")],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(achieveA);
        var initialState = State.From([new GroundFact("B")]);
        var goal = Goal.Of(new Fact("A"), new Fact("B"));

        var result = Planner.Plan(initialState, schemas, goal, TestOptions.Backward, TestContext.Current.CancellationToken);

        if (result.IsSuccess)
        {
            PlanAssertions.AssertPlanIsSound(initialState, result.Value.Plan);
        }
        else
        {
            Assert.Equal(PlanningFailureKind.SearchExhausted, result.Error.Kind);
        }
    }

    // --- the complete clobber check (ADR-0009; docs/designs/planner.md's "The Clobber Check") ---
    // unit tests for the probe, rule 2's checking, and the invariants Task 3's Done criteria name
    // directly: the probe's three outcomes on zero-, one-, and two-argument facts; rule 2's three
    // outcomes including a var-var nogood; settled nogoods dropped from the child; a violated
    // child consuming no sequence number (both moves); and the pending-at-solution assertion.

    [Fact]
    public void ProbeClobber_ZeroArgumentFacts_AllThreeOutcomes()
    {
        // Zero-argument facts: unification never needs a binding, so "unifies but not identical"
        // (Constrain) is unreachable here — only NoClobber (different functor) and Prune (same
        // functor) are possible.
        var theta = Substitution.Empty;

        Assert.IsType<ClobberProbe.NoClobber>(Planner.ProbeClobber(new Fact("d"), new Fact("e"), theta));
        Assert.IsType<ClobberProbe.Prune>(Planner.ProbeClobber(new Fact("d"), new Fact("d"), theta));
    }

    [Fact]
    public void ProbeClobber_OneArgumentFacts_AllThreeOutcomes()
    {
        var theta = Substitution.Empty;

        // NoClobber: the two constants can never be the same fact.
        Assert.IsType<ClobberProbe.NoClobber>(
            Planner.ProbeClobber(new Fact("d", Constant.Of("a")), new Fact("d", Constant.Of("b")), theta));

        // Prune: already the same fact, no binding needed.
        Assert.IsType<ClobberProbe.Prune>(
            Planner.ProbeClobber(new Fact("d", Constant.Of("a")), new Fact("d", Constant.Of("a")), theta));

        // Constrain: unifiable only by binding the still-free ?x.
        var outcome = Assert.IsType<ClobberProbe.Constrain>(
            Planner.ProbeClobber(new Fact("d", new Variable("x")), new Fact("d", Constant.Of("a")), theta));
        Assert.Equal(new Fact("d", new Variable("x")), outcome.Nogood.Deleted);
        Assert.Equal(new Fact("d", Constant.Of("a")), outcome.Nogood.Needed);
    }

    [Fact]
    public void ProbeClobber_TwoArgumentFacts_AllThreeOutcomes()
    {
        var theta = Substitution.Empty;

        // NoClobber: the second argument can never be the same constant.
        Assert.IsType<ClobberProbe.NoClobber>(
            Planner.ProbeClobber(
                new Fact("p", Constant.Of("a"), Constant.Of("b")),
                new Fact("p", Constant.Of("a"), Constant.Of("c")),
                theta));

        // Prune: already the same fact in both arguments.
        Assert.IsType<ClobberProbe.Prune>(
            Planner.ProbeClobber(
                new Fact("p", Constant.Of("a"), Constant.Of("b")),
                new Fact("p", Constant.Of("a"), Constant.Of("b")),
                theta));

        // Constrain: unifiable only by binding both ?x and ?y — the design's multi-argument case
        // (link(a, b) / link(a, c) / Cut(?x, ?y)): a genuine multi-argument clobber must forbid
        // the WHOLE unifier, not two separate per-argument disequalities, or it would over-prune
        // Cut(a, c).
        Assert.IsType<ClobberProbe.Constrain>(
            Planner.ProbeClobber(
                new Fact("p", new Variable("x"), new Variable("y")),
                new Fact("p", Constant.Of("a"), Constant.Of("b")),
                theta));
    }

    [Fact]
    public void CheckNogoods_VarVarNogood_IsViolatedByALaterBindingThatAliasesThem()
    {
        // p(?a) vs p(?b) unify only by aliasing ?a and ?b to each other — under the empty
        // substitution that is a Constrain, not a Prune, because no binding is forced YET.
        var outcome = Assert.IsType<ClobberProbe.Constrain>(
            Planner.ProbeClobber(new Fact("p", new Variable("a")), new Fact("p", new Variable("b")), Substitution.Empty));
        var nogood = outcome.Nogood;

        // Settled: a substitution binding both to DIFFERENT ground constants can never alias them.
        var settledTheta = Unifier.Unify(new Variable("a"), Constant.Of("x"), Substitution.Empty)!;
        settledTheta = Unifier.Unify(new Variable("b"), Constant.Of("y"), settledTheta)!;
        var settled = Planner.CheckNogoods([nogood], settledTheta);
        Assert.NotNull(settled);
        Assert.Empty(settled);

        // Pending: a substitution that leaves both free still carries the nogood.
        var pending = Planner.CheckNogoods([nogood], Substitution.Empty);
        Assert.NotNull(pending);
        Assert.Single(pending);

        // Violated: a later binding ?a ↦ ?b makes p(?a) and p(?b) walk to the same term.
        var violatingTheta = Unifier.Unify(new Variable("a"), new Variable("b"), Substitution.Empty)!;
        Assert.Null(Planner.CheckNogoods([nogood], violatingTheta));
    }

    [Fact]
    public void CheckNogoods_DropsASettledNogoodButKeepsAPendingOne()
    {
        // Two nogoods on the same list: one settles (its two facts can never unify again once ?x
        // is ground), one stays pending (its variable is still free). Only the pending one should
        // survive in the returned list, in order.
        var settledSource = Assert.IsType<ClobberProbe.Constrain>(
            Planner.ProbeClobber(new Fact("d", new Variable("x")), new Fact("d", Constant.Of("q")), Substitution.Empty)).Nogood;
        var pendingSource = Assert.IsType<ClobberProbe.Constrain>(
            Planner.ProbeClobber(new Fact("e", new Variable("y")), new Fact("e", Constant.Of("r")), Substitution.Empty)).Nogood;

        // Bind ?x to something other than q, which settles the first nogood; leave ?y free, which
        // keeps the second pending.
        var theta = Unifier.Unify(new Variable("x"), Constant.Of("not-q"), Substitution.Empty)!;

        var pending = Planner.CheckNogoods([settledSource, pendingSource], theta);
        Assert.NotNull(pending);
        var single = Assert.Single(pending);
        Assert.Equal(pendingSource, single);
    }

    private static List<SearchNode> RunResolveMove(
        SearchNode node,
        Fact condition,
        ImmutableList<Fact> openWithoutCondition,
        State initialState,
        PlannerOptions? options = null)
    {
        var children = new List<SearchNode>();
        var sequence = 0L;
        Planner.ResolveMove(
            node,
            condition,
            openWithoutCondition,
            initialState,
            limits: [],
            options ?? TestOptions.Backward,
            candidate => children.Add(candidate with { Sequence = sequence++ }));
        return children;
    }

    private static List<SearchNode> RunRegressMove(
        SearchNode node,
        Fact condition,
        ImmutableList<Fact> openWithoutCondition,
        State initialState,
        SchemaSet schemas,
        PlannerOptions? options = null)
    {
        var children = new List<SearchNode>();
        var sequence = 0L;
        Planner.RegressMove(
            node,
            condition,
            openWithoutCondition,
            initialState,
            schemas,
            options ?? TestOptions.Backward,
            reportPlanLengthBoundPruned: static () => { },
            candidate => children.Add(candidate with { Sequence = sequence++ }));
        return children;
    }

    [Fact]
    public void ADischargedProtectedConditionIsNotProbedButAKeptOneIs()
    {
        // Refresh deletes p(a) and adds it back. Protected p(a): the discharging branch drops it
        // from Protected (and does not move it to Open) and is not probed; the kept branch is
        // probed, the delete is identical to the protected fact, and it is pruned (design D2).
        var refresh = new OperatorSchema(
            "Refresh", parameters: [], preconditions: [],
            addList: [new Fact("p", Constant.Of("a")), new Fact("q")],
            deleteList: [new Fact("p", Constant.Of("a"))],
            cost: new StaticCost(new Cost(1)));
        var schemas = CreateSchemas(refresh);
        var node = new SearchNode(
            Open: ImmutableList.Create(new Fact("q")),
            Protected: ImmutableList.Create(new Fact("p", Constant.Of("a"))),
            Theta: Substitution.Empty,
            Plan: ImmutableList<OperatorSchema>.Empty,
            Nogoods: ImmutableList<Nogood>.Empty,
            G: 0,
            Sequence: 0);

        var children = RunRegressMove(
            node, new Fact("q"), ImmutableList<Fact>.Empty, State.Empty, schemas);

        var child = Assert.Single(children);
        Assert.Empty(child.Protected);
        Assert.Empty(child.Open);
    }

    [Fact]
    public void AViolatedResolveChild_ConsumesNoSequenceNumber()
    {
        // Node carries a nogood d(?x) ≠ d(a), as a prior regress move would have recorded it.
        // Resolving d(?x) against three candidates in a fixed order — d(a) (violates: identical
        // to the nogood), d(b), d(c) (both settle it) — must push exactly two children, and their
        // sequence numbers must be consecutive from the starting counter with no gap for the
        // skipped, violated candidate.
        var nogood = Assert.IsType<ClobberProbe.Constrain>(
            Planner.ProbeClobber(new Fact("d", new Variable("x")), new Fact("d", Constant.Of("a")), Substitution.Empty)).Nogood;
        var node = new SearchNode(
            Open: ImmutableList.Create(new Fact("d", new Variable("x"))),
            Protected: ImmutableList<Fact>.Empty,
            Theta: Substitution.Empty,
            Plan: ImmutableList<OperatorSchema>.Empty,
            Nogoods: ImmutableList.Create(nogood),
            G: 0,
            Sequence: 0);
        var condition = new Fact("d", new Variable("x"));
        var openWithoutCondition = ImmutableList<Fact>.Empty;
        var initialState = State.From([
            new GroundFact("d", Constant.Of("a")),
            new GroundFact("d", Constant.Of("b")),
            new GroundFact("d", Constant.Of("c")),
        ]);
        var ascendingByDisplay = Comparer<GroundFact>.Create(
            static (a, b) => string.CompareOrdinal(a.ToString(), b.ToString()));
        var options = TestOptions.Ordered(ascendingByDisplay);

        var children = RunResolveMove(node, condition, openWithoutCondition, initialState, options);

        Assert.Equal(2, children.Count);
        Assert.Equal([0L, 1L], children.Select(static child => child.Sequence));
        // Both surviving children settled the nogood (bound ?x to something other than a), so
        // neither carries it forward.
        Assert.All(children, static child => Assert.Empty(child.Nogoods));
    }

    [Fact]
    public void AViolatedRegressChild_AlsoConsumesNoSequenceNumber()
    {
        // Mirror of the resolve-side test above, but for RegressMove's own check (design
        // "Expanding a node" step 3.2): the branch's post-discharge θ″ already forces a parent
        // nogood to be identical, so the regressed child must not be pushed and must not consume a
        // sequence number either. Act (no preconditions) always matches; only the parent's own
        // already-identical nogood decides whether it violates.
        var actGroundSchema = new OperatorSchema(
            "Act", parameters: [], preconditions: [], addList: [new Fact("achieved")], deleteList: [],
            cost: new StaticCost(new Cost(1)));

        // Parent already carries a nogood that is identical under the EMPTY substitution
        // (d(a) vs d(a)) — an already-violated nogood is not realistic output of rule 1 (a Prune
        // never becomes a Nogood), but rule 2 must treat it as such wherever it is found, which is
        // exactly what this test isolates without needing a second schema to manufacture the
        // violation via regress.
        var nogood = new Nogood(new Fact("d", Constant.Of("a")), new Fact("d", Constant.Of("a")));
        var node = new SearchNode(
            Open: ImmutableList.Create(new Fact("wants")),
            Protected: ImmutableList<Fact>.Empty,
            Theta: Substitution.Empty,
            Plan: ImmutableList<OperatorSchema>.Empty,
            Nogoods: ImmutableList.Create(nogood),
            G: 0,
            Sequence: 0);
        var schemas = CreateSchemas(actGroundSchema);
        var condition = new Fact("wants");
        var openWithoutCondition = ImmutableList<Fact>.Empty;

        var children = RunRegressMove(node, condition, openWithoutCondition, State.Empty, schemas);

        Assert.Empty(children);
    }
}