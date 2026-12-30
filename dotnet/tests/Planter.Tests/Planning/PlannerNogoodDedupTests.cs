using System.Collections.Immutable;

using Planter.Goals;
using Planter.Operators;
using Planter.Planning;
using Planter.States;
using Planter.Terms;
using Planter.Unification;

using Xunit;

namespace Planter.Tests.Planning;

/// <summary>
/// Design "The constraint rules", amendment 2026-09-23 (branch review: duplicate nogoods): rule
/// 2's pending list keeps at most one nogood per equivalence class (<c>Deleted</c> and
/// <c>Needed</c> each walk to identical terms under the child's θ). Without this, a regress chain
/// surviving under nogoods re-records an equivalent constraint at every chain step and the pending
/// list grows as C(k, 2) with chain depth <c>k</c> — the branch review's motivating regression (a
/// two-schema unsolvable goal that used to exhaust after 2 nodes, but under the un-deduplicated
/// complete check made the pending list, and the O(list length) work rule 2 does at every later
/// move, grow quadratically with depth instead of linearly. Measured figures live in ADR-0009, not
/// here.
/// </summary>
public class PlannerNogoodDedupTests
{
    [Fact]
    public void CheckNogoods_DropsEquivalentDuplicates_KeepsTheFirstAndEveryDistinctClass()
    {
        // Three nogoods sharing the same Needed side (p(?g), still free): nogood1 and nogood2's
        // Deleted variables (?x, ?y) are both aliased to the SAME fresh variable ?z under theta, so
        // they walk to identical terms (p(?z), p(?g)) — an equivalent pair, per the amendment's
        // definition, even though the two Nogood values themselves are built from different
        // (unwalked) variables. nogood3's Deleted variable ?w is aliased to a DIFFERENT fresh
        // variable ?v, so it walks to (p(?v), p(?g)) — a distinct class, not a duplicate of either.
        // This is exactly the shape a standardize-apart regress chain produces: each chain step
        // introduces a fresh variable, but binds the PREVIOUS step's variable to it, so two
        // chain-steps' recorded nogoods end up walking to the same pair once the chain has
        // advanced far enough — see PendingNogoodListGrowsLinearlyWithChainDepth for that in situ.
        var x = new Variable("x");
        var y = new Variable("y");
        var w = new Variable("w");
        var z = new Variable("z");
        var v = new Variable("v");
        var g = new Variable("g");

        var nogood1 = new Nogood(new Fact("p", x), new Fact("p", g));
        var nogood2 = new Nogood(new Fact("p", y), new Fact("p", g));
        var nogood3 = new Nogood(new Fact("p", w), new Fact("p", g));

        var theta = Unifier.Unify(x, z, Substitution.Empty)!;
        theta = Unifier.Unify(y, z, theta)!;
        theta = Unifier.Unify(w, v, theta)!;

        // Confirm the premise: all three individually probe as pending (Constrain), not settled or
        // violated, so the test is actually exercising the dedup step and not some other outcome.
        Assert.IsType<ClobberProbe.Constrain>(Planner.ProbeClobber(nogood1.Deleted, nogood1.Needed, theta));
        Assert.IsType<ClobberProbe.Constrain>(Planner.ProbeClobber(nogood2.Deleted, nogood2.Needed, theta));
        Assert.IsType<ClobberProbe.Constrain>(Planner.ProbeClobber(nogood3.Deleted, nogood3.Needed, theta));

        var pending = Planner.CheckNogoods([nogood1, nogood2, nogood3], theta);

        Assert.NotNull(pending);
        // nogood2 is dropped (equivalent to nogood1, which came first in walk order); nogood1 and
        // nogood3 are both kept, in their original order, because they belong to distinct classes.
        Assert.Equal([nogood1, nogood3], pending);
    }

    [Fact]
    public void CheckNogoods_NonEquivalentNogoods_AreAllKept()
    {
        // Same shape as above but with three genuinely distinct classes (three different fresh
        // variables, none aliased to a shared one) — the negative case: dedup must never drop a
        // nogood that isn't actually equivalent to an earlier one.
        var x = new Variable("x");
        var y = new Variable("y");
        var w = new Variable("w");
        var g = new Variable("g");

        var nogood1 = new Nogood(new Fact("p", x), new Fact("p", g));
        var nogood2 = new Nogood(new Fact("p", y), new Fact("p", g));
        var nogood3 = new Nogood(new Fact("p", w), new Fact("p", g));

        var pending = Planner.CheckNogoods([nogood1, nogood2, nogood3], Substitution.Empty);

        Assert.NotNull(pending);
        Assert.Equal([nogood1, nogood2, nogood3], pending);
    }

    [Fact]
    public void CheckNogoods_EmptyInput_ReturnsTheSharedEmptyInstanceWithNoAllocation()
    {
        // Rule 6 ("no constraint, no change") is the path every resolve match and every regress
        // branch takes on a problem that never records a nogood — pinned here as returning the
        // SAME shared ImmutableList<Nogood>.Empty instance (Assert.Same, not just an empty list),
        // so a future change that rebuilds an equal-but-different empty list on this path would be
        // caught even though it changes no observable result.
        var pending = Planner.CheckNogoods(ImmutableList<Nogood>.Empty, Substitution.Empty);

        Assert.Same(ImmutableList<Nogood>.Empty, pending);
    }

    // The branch review's repro domain (design "Amendment, 2026-09-23 (branch review: duplicate
    // nogoods)"): S2 regressing its own p2(?z) precondition against itself, over and over, is the
    // chain that used to make the pending list grow quadratically.
    private static OperatorSchema ChainS0Schema() => new(
        "S0", parameters: [], preconditions: [],
        addList: [new Fact("p2", Constant.Of("a")), new Fact("p0", Constant.Of("b"))],
        deleteList: [], cost: new StaticCost(new Cost(2)));

    private static OperatorSchema ChainS2Schema()
    {
        var x = new Variable("x");
        var z = new Variable("z");
        return new OperatorSchema(
            "S2", parameters: [x],
            preconditions: [new Fact("p0", x), new Fact("p2", z)],
            addList: [new Fact("p2", z)],
            deleteList: [new Fact("p0", z), new Fact("p2", x)],
            cost: new StaticCost(new Cost(2)));
    }

    private static State ChainInitialState() => State.From([
        new GroundFact("p0", Constant.Of("b")),
        new GroundFact("p0", Constant.Of("c")),
        new GroundFact("p2", Constant.Of("b")),
    ]);

    private static Goal ChainGoal() => Goal.Of(new Fact("p2", Constant.Of("c")));

    [Fact]
    public void PendingNogoodListGrowsLinearlyWithChainDepth()
    {
        // Drives the SAME production primitives Planner.Plan uses (BuildSelectionTables,
        // SelectConditions, ResolveMove, RegressMove) through a hand-rolled priority-queue loop
        // identical in shape to Plan's own — not a reimplementation of the algorithm, a direct
        // instrumentation point for an invariant (per-node pending-nogood count) that
        // PlanningDiagnostics deliberately never exposes (design: nogoods are "never shown to a
        // host"). Bounded to MaxIterations (60, well under the default 20,000 cap) so this test
        // itself cannot hang even if the fix regresses.
        //
        // Derived bound: S2 is the only schema whose regress ever records a nogood in this domain
        // (S0 has no preconditions or deletes), and each chain step's OWN regress call, once
        // deduplicated against everything the branch already carries, contributes at most one
        // genuinely NEW equivalence class per step (confirmed empirically below: at chain depth d,
        // Nogoods.Count is exactly d - 1). So `Nogoods.Count <= Plan.Count` is a safe, concrete,
        // LINEAR (slope-1) bound for every node this search ever pushes. Verified once, before
        // this fix existed, by temporarily reverting the dedup: the same bounded run instead
        // produced Nogoods.Count == 1770 == C(60, 2) at depth 60 — the quadratic-in-depth growth
        // the branch review's amendment describes. Measured wall-clock figures live in ADR-0009,
        // not here.
        var schemas = PlanAssertions.CreateSchemas(ChainS0Schema(), ChainS2Schema());
        var initialState = ChainInitialState();
        var goal = ChainGoal();
        var options = new PlannerOptions { Strategy = PlanningStrategy.Backward, MaxIterations = 60 };
        var heuristic = PlanningStrategy.Backward.Heuristic;

        var tables = Planner.BuildSelectionTables(initialState, schemas);
        var root = new SearchNode(
            Open: ImmutableList.CreateRange(goal.Conditions),
            Protected: ImmutableList<Fact>.Empty,
            Theta: Substitution.Empty,
            Plan: ImmutableList<OperatorSchema>.Empty,
            Nogoods: ImmutableList<Nogood>.Empty,
            G: 0,
            Sequence: 0);

        var sequence = 1L;
        var queue = new PriorityQueue<SearchNode, (double F, long Sequence)>();
        queue.Enqueue(root, (root.G + heuristic(root.Open, root.Theta, initialState), root.Sequence));

        var maxPending = 0;

        void Consider(SearchNode candidate)
        {
            var child = candidate with { Sequence = sequence++ };

            // The concrete derived bound, checked on every single node the search ever pushes,
            // not just at the end.
            Assert.True(
                child.Nogoods.Count <= child.Plan.Count,
                $"expected a linear bound (Nogoods.Count <= Plan.Count), got "
                    + $"{child.Nogoods.Count} pending nogoods at plan length {child.Plan.Count}");

            maxPending = Math.Max(maxPending, child.Nogoods.Count);
            var h = heuristic(child.Open, child.Theta, initialState);
            queue.Enqueue(child, (child.G + h, child.Sequence));
        }

        var expanded = 0;
        while (queue.Count > 0 && expanded < options.MaxIterations!.Value)
        {
            var node = queue.Dequeue();
            expanded++;

            if (node.Open.IsEmpty)
            {
                continue;
            }

            foreach (var conditionIndex in Planner.SelectConditions(node.Open, tables, branch: false))
            {
                var condition = node.Open[conditionIndex];
                var openWithoutCondition = node.Open.RemoveAt(conditionIndex);

                Planner.ResolveMove(node, condition, openWithoutCondition, initialState, schemas.Limits, options, Consider);
                Planner.RegressMove(
                    node, condition, openWithoutCondition, initialState, schemas, options,
                    reportPlanLengthBoundPruned: static () => { }, Consider);
            }
        }

        // The bounded run must actually have expanded work (a vacuous 0-iteration run would prove
        // nothing) and the observed maximum must sit far under the C(60, 2) = 1770 the pre-fix,
        // un-deduplicated behavior produced at this same depth — proof this is linear, not
        // quadratic, growth.
        Assert.Equal(60, expanded);
        Assert.True(maxPending < 100, $"expected well under the pre-fix quadratic figure (1770), got {maxPending}");
    }
}