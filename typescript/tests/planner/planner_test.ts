import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/state.ts";
import { Cost } from "../../src/planner/cost.ts";
import { Goal } from "../../src/planner/goal.ts";
import { PlannerOptions } from "../../src/planner/options.ts";
import {
  buildSelectionTables,
  enumerateDischarges,
  type PlanningFailure,
  type PlanningOutcome,
  type PlanningSuccess,
  selectConditions,
  type DischargeBranch,
} from "../../src/planner/planner.ts";
import { ActionCost, OperatorSchema, plainAdds } from "../../src/planner/schema.ts";
import { SchemaSet } from "../../src/planner/schema_set.ts";
import { compareCanonical, type Fact, GroundFact } from "../../src/unification/fact.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import type { Variable } from "../../src/unification/term.ts";

const cost = (n: number): Cost => unwrap(Cost.create(n));
const gfact = (functor: string, ...args: string[]): GroundFact =>
  unwrap(GroundFact.create(functor, args.map(c)));

interface SchemaSpec {
  name: string;
  parameters?: Variable[];
  pre?: Fact[];
  add?: Fact[];
  del?: Fact[];
  cost?: number;
}
const schema = (spec: SchemaSpec): OperatorSchema =>
  unwrap(
    OperatorSchema.create({
      name: spec.name,
      parameters: spec.parameters,
      preconditions: spec.pre,
      addList: spec.add,
      deleteList: spec.del,
      cost: ActionCost.static(cost(spec.cost ?? 1)),
    }),
  );
const schemaSet = (...specs: SchemaSpec[]): SchemaSet =>
  unwrap(SchemaSet.create(specs.map(schema)));

function success(outcome: PlanningOutcome): PlanningSuccess {
  if (outcome.kind !== "success") {
    throw new Error(`expected a plan, got failure: ${outcome}`);
  }
  return outcome;
}
function failure(outcome: PlanningOutcome): PlanningFailure {
  if (outcome.kind !== "failure") throw new Error("expected a failure, got a plan");
  return outcome;
}
const names = (s: PlanningSuccess): string[] => s.plan.steps.map((step) => step.schemaName);
const options = (init: BackwardInit): PlannerOptions =>
  unwrap(PlannerOptions.create(backwardInit(init)));

// --- the firewood domain (docs/designs/planner.md's worked trace) ---

const getAxe: SchemaSpec = {
  name: "GetAxe",
  pre: [fact("axeAvailable")],
  add: [fact("hasAxe")],
  cost: 2,
};
const chopLog: SchemaSpec = {
  name: "ChopLog",
  parameters: [v("tree")],
  pre: [fact("mature", v("tree")), fact("hasAxe")],
  add: [fact("log", v("tree")), fact("felled", v("tree"))],
  del: [fact("mature", v("tree"))],
  cost: 4,
};
const makeFirewood: SchemaSpec = {
  name: "MakeFirewood",
  parameters: [v("log")],
  pre: [fact("log", v("log"))],
  add: [fact("hasFirewood")],
  del: [fact("log", v("log"))],
  cost: 1,
};
const firewoodSchemas = (): SchemaSet => schemaSet(getAxe, chopLog, makeFirewood);
const firewoodState = (): State =>
  State.fromFacts([gfact("mature", "oak3"), gfact("mature", "birch7"), gfact("axeAvailable")]);
const firewoodGoal = (): Goal => Goal.of([fact("hasFirewood")]);
// With no candidate ordering the planner tries `mature(birch7)` before `mature(oak3)` (canonical
// condition order, ascending). The worked trace names oak3, so this ordering puts oak3 first the
// way a host would: descending by rendering.
const preferOak3 = (a: GroundFact, b: GroundFact): 0 | 1 | -1 =>
  a.toString() < b.toString() ? 1 : a.toString() > b.toString() ? -1 : 0;

function woodcutterState(): State {
  const facts = Array.from({ length: 20 }, (_, i) => gfact("mature", `tree${i}`));
  facts.push(gfact("axeAvailable"));
  return State.fromFacts(facts);
}

test("firewood worked trace yields the exact plan at cost 7 in 6 expansions", () => {
  const result = success(
    plan(
      firewoodState(),
      firewoodSchemas(),
      firewoodGoal(),
      options({ candidateOrdering: preferOak3 }),
    ),
  );
  const steps = result.plan.steps;
  assert.deepEqual(names(result), ["GetAxe", "ChopLog", "MakeFirewood"]);
  assert.deepEqual(steps[1].arguments, [c("oak3")]);
  assert.deepEqual(steps[2].arguments, [c("oak3")]);
  assert.equal(result.plan.totalCost.value, 7);
  assert.equal(result.diagnostics.nodesExpanded, 6); // corpus/Domains/firewood-basic.json

  assert.deepEqual(steps[0].preconditions, [gfact("axeAvailable")]);
  assert.deepEqual(steps[0].addList, [gfact("hasAxe")]);
  assert.deepEqual(steps[0].deleteList, []);
  assert.deepEqual(steps[1].preconditions, [gfact("mature", "oak3"), gfact("hasAxe")]);
  assert.deepEqual(steps[1].addList, [gfact("log", "oak3"), gfact("felled", "oak3")]);
  assert.deepEqual(steps[1].deleteList, [gfact("mature", "oak3")]);
  assert.deepEqual(steps[2].preconditions, [gfact("log", "oak3")]);
  assert.deepEqual(steps[2].addList, [gfact("hasFirewood")]);
  assert.deepEqual(steps[2].deleteList, [gfact("log", "oak3")]);

  assert.equal(result.diagnostics.closestGoalSet.length, 0);
  assert.equal(result.diagnostics.closestPartialPlanLength, 3);
  assert.ok(result.plan.simulate(firewoodState()).ok);
});

test("the plan's goal is the goal that was asked for", () => {
  const goal = firewoodGoal();
  assert.ok(success(plan(firewoodState(), firewoodSchemas(), goal)).plan.goal.equals(goal));
});

test("an empty goal returns the empty plan at cost 0 with zero expansions", () => {
  const result = success(plan(State.empty(), schemaSet(), Goal.of([])));
  assert.ok(result.plan.isEmpty);
  assert.equal(result.plan.totalCost.value, 0);
  assert.equal(result.diagnostics.nodesExpanded, 0);
});

test("a goal already satisfied returns the empty plan with zero expansions", () => {
  const result = success(
    plan(State.fromFacts([gfact("hasFirewood")]), schemaSet(), firewoodGoal()),
  );
  assert.ok(result.plan.isEmpty);
  assert.equal(result.plan.totalCost.value, 0);
  assert.equal(result.diagnostics.nodesExpanded, 0);
  assert.equal(result.diagnostics.closestGoalSet.length, 0);
});

test("a goal satisfied under bindings is also on the fast path", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const result = success(plan(state, firewoodSchemas(), Goal.of([fact("mature", v("t"))])));
  assert.equal(result.diagnostics.nodesExpanded, 0);
});

test("identical inputs produce identical plans and node counts twice", () => {
  const run = (): PlanningSuccess =>
    success(plan(firewoodState(), firewoodSchemas(), firewoodGoal()));
  const first = run();
  const second = run();
  assert.ok(first.plan.equals(second.plan));
  assert.equal(first.diagnostics.nodesExpanded, second.diagnostics.nodesExpanded);
});

test("plan steps carry the ground bindings the search chose", () => {
  const result = success(
    plan(firewoodState(), firewoodSchemas(), Goal.of([fact("log", v("any"))])),
  );
  const chop = result.plan.steps.find((s) => s.schemaName === "ChopLog");
  assert.ok(chop !== undefined);
  // Both trees match `mature(?tree)` at the same `f`. With no candidate ordering the planner
  // tries them in the canonical condition order, ascending, so `mature(birch7)` is tried first
  // and is the tree the plan chops, although the state was built with `oak3` first.
  assert.deepEqual(chop.arguments, [c("birch7")]);
});

test("a clobbering branch is pruned in favor of the non-clobbering operator", () => {
  const schemas = schemaSet(
    { name: "MakeUnsafe", add: [fact("safe")], del: [fact("mature", c("oak3"))] },
    { name: "MakeSafe", add: [fact("safe")] },
  );
  const goal = Goal.of([fact("safe"), fact("mature", c("oak3"))]);
  const result = success(plan(State.fromFacts([gfact("mature", "oak3")]), schemas, goal));
  assert.deepEqual(names(result), ["MakeSafe"]);
});

// --- failures ---

test("an unsatisfiable goal with no schemas exhausts the search", () => {
  const f = failure(plan(State.empty(), schemaSet(), firewoodGoal()));
  assert.equal(f.failureKind, "searchExhausted");
  assert.equal(f.ungrounded, undefined);
});

test("a goal with no applicable schema exhausts the search without a length-cap flag", () => {
  const f = failure(plan(firewoodState(), firewoodSchemas(), Goal.of([fact("hasWings")])));
  assert.equal(f.failureKind, "searchExhausted");
  assert.equal(f.diagnostics.planLengthBoundPruned, false);
});

test("a tiny iteration limit reaches the iteration limit with diagnostics", () => {
  const f = failure(
    plan(State.empty(), firewoodSchemas(), firewoodGoal(), options({ maxIterations: 1 })),
  );
  assert.equal(f.failureKind, "iterationLimitReached");
  assert.equal(f.diagnostics.nodesExpanded, 1);
  assert.ok(f.diagnostics.closestGoalSet.length > 0);
});

test("maxIterations 0 fails before any expansion; a null bound searches to exhaustion", () => {
  const zero = failure(
    plan(firewoodState(), firewoodSchemas(), firewoodGoal(), options({ maxIterations: 0 })),
  );
  assert.equal(zero.failureKind, "iterationLimitReached");
  assert.equal(zero.diagnostics.nodesExpanded, 0);
  const unbounded = failure(
    plan(
      firewoodState(),
      firewoodSchemas(),
      Goal.of([fact("hasCabin")]),
      options({ maxIterations: null }),
    ),
  );
  assert.equal(unbounded.failureKind, "searchExhausted");
});

// --- unground plan step (ADR-0005) ---

const explore: SchemaSpec = {
  name: "Explore",
  parameters: [v("to")],
  pre: [fact("hasMap")],
  add: [fact("visited", v("to"))],
};
const visitKnown: SchemaSpec = {
  name: "VisitKnown",
  parameters: [v("x")],
  pre: [fact("known", v("x"))],
  add: [fact("visited", v("x"))],
  cost: 5,
};

test("an unpinned existential goal fails with ungroundPlanStep naming schema and parameter", () => {
  const f = failure(
    plan(
      State.fromFacts([gfact("hasMap")]),
      schemaSet(explore),
      Goal.of([fact("visited", v("somewhere"))]),
    ),
  );
  assert.equal(f.failureKind, "ungroundPlanStep");
  assert.equal(f.ungrounded?.schemaName, "Explore");
  assert.equal(f.ungrounded?.offendingSymbol, "?to");
  assert.ok(f.diagnostics.nodesExpanded >= 1);
  assert.equal(f.diagnostics.closestGoalSet.length, 0);
  assert.equal(f.diagnostics.closestPartialPlanLength, 1);
});

test("a cheaper unground solution is skipped for a later groundable one", () => {
  const state = State.fromFacts([gfact("hasMap"), gfact("known", "a")]);
  const result = success(
    plan(state, schemaSet(explore, visitKnown), Goal.of([fact("visited", v("s"))])),
  );
  assert.deepEqual(names(result), ["VisitKnown"]);
  assert.deepEqual(result.plan.steps[0].arguments, [c("a")]);
  assert.equal(result.plan.totalCost.value, 5);
});

test("a bound tripped after a skipped unground solution carries no payload", () => {
  const state = State.fromFacts([gfact("hasMap"), gfact("known", "a")]);
  // Expansions: the root, Explore's child, then Explore's unground solution (skipped).
  const f = failure(
    plan(
      state,
      schemaSet(explore, visitKnown),
      Goal.of([fact("visited", v("s"))]),
      options({ maxIterations: 3 }),
    ),
  );
  assert.equal(f.failureKind, "iterationLimitReached");
  assert.equal(f.diagnostics.nodesExpanded, 3);
  assert.equal(f.ungrounded, undefined);
});

// --- Epic 14: step reuse (ADR-0008) ---

test("one chop serves two goal conditions, for both goal orders, in 7 expansions", () => {
  const conditions = [fact("hasFirewood"), fact("felled", c("tree7"))];
  const results = [conditions, [...conditions].reverse()].map((order) =>
    success(plan(woodcutterState(), firewoodSchemas(), Goal.of(order))),
  );
  for (const result of results) {
    assert.deepEqual(names(result), ["GetAxe", "ChopLog", "MakeFirewood"]);
    assert.deepEqual(result.plan.steps[1].arguments, [c("tree7")]);
    assert.deepEqual(result.plan.steps[2].arguments, [c("tree7")]);
    assert.equal(result.plan.totalCost.value, 7);
    assert.equal(result.diagnostics.nodesExpanded, 7);
  }
  assert.deepEqual(results[0].plan.steps.map(String), results[1].plan.steps.map(String));
});

test("a reused step is charged once", () => {
  const goal = Goal.of([fact("felled", c("tree1")), fact("felled", c("tree2"))]);
  const result = success(plan(woodcutterState(), firewoodSchemas(), goal));
  assert.equal(result.plan.steps.length, 3);
  assert.equal(result.plan.totalCost.value, 10);
  assert.equal(names(result).filter((n) => n === "GetAxe").length, 1);
  const chopped = result.plan.steps
    .filter((s) => s.schemaName === "ChopLog")
    .map((s) => s.arguments[0].toString())
    .sort();
  assert.deepEqual(chopped, ["tree1", "tree2"]);
});

test("a forced binding does not destroy the only plan (Make(?y) counterexample)", () => {
  const make: SchemaSpec = {
    name: "Make",
    parameters: [v("y")],
    pre: [fact("ready", v("y"))],
    add: [fact("p", v("y")), fact("q", v("y"))],
  };
  const state = State.fromFacts([gfact("ready", "b"), gfact("q", "a")]);
  const result = success(
    plan(state, schemaSet(make), Goal.of([fact("p", v("x")), fact("q", c("a"))])),
  );
  assert.deepEqual(names(result), ["Make"]);
  assert.deepEqual(result.plan.steps[0].arguments, [c("b")]);
});

test("the free match does not suppress the binding fork (Act(?y) counterexample)", () => {
  const act: SchemaSpec = {
    name: "Act",
    parameters: [v("y")],
    add: [fact("g"), fact("p", c("a")), fact("p", v("y"))],
  };
  const result = success(
    plan(State.empty(), schemaSet(act), Goal.of([fact("g"), fact("p", c("a"))])),
  );
  assert.deepEqual(names(result), ["Act"]);
  assert.deepEqual(result.plan.steps[0].arguments, [c("a")]);
});

test("an instance that re-adds what it deletes is not pruned", () => {
  const refresh: SchemaSpec = {
    name: "Refresh",
    parameters: [v("x")],
    add: [fact("p", v("x")), fact("q", v("x"))],
    del: [fact("p", v("x"))],
  };
  const result = success(
    plan(State.empty(), schemaSet(refresh), Goal.of([fact("q", c("a")), fact("p", c("a"))])),
  );
  assert.deepEqual(names(result), ["Refresh"]);
  assert.deepEqual(result.plan.steps[0].arguments, [c("a")]);
  assert.equal(result.plan.totalCost.value, 1);
});

// --- F1 and F2 (planner-completeness-audit-followups, design D1 and D2) ---

const stepNames = (s: PlanningSuccess): string[] => s.plan.steps.map(String);

// `Op1` needs `q` and adds `s`; two decoys also add `s` behind an unsatisfiable precondition.
// With three achievers of `s` against one resolution of `p(a)`, the default selection rule picks
// `p(a)` first, so it is resolved against the state and protected before `s` is regressed.
const refreshDomain = (refresh: SchemaSpec): SchemaSet =>
  schemaSet(
    refresh,
    { name: "Op1", pre: [fact("q")], add: [fact("s")] },
    { name: "Dec1", pre: [fact("never")], add: [fact("s")] },
    { name: "Dec2", pre: [fact("never")], add: [fact("s")] },
  );

const bothBranchings = [false, true];
const planWith = (
  state: State,
  schemas: SchemaSet,
  goal: Goal,
  branching: boolean,
): PlanningSuccess =>
  success(plan(state, schemas, goal, options({ branchOverTiedConditions: branching })));

test("a free discharge keeps the branch that grounds the plan (F1)", () => {
  // Regressing Mk for g freely discharges h(a); only the kept branch lets Sx(?x) regress for
  // h(a) and bind ?x to a. The relaxed branch reaches Sx(?x) for k alone and ends unground.
  const schemas = schemaSet(
    { name: "Mk", pre: [fact("k")], add: [fact("g"), fact("h", c("a"))] },
    { name: "Sx", parameters: [v("x")], add: [fact("h", v("x")), fact("k")] },
  );
  const goal = Goal.of([fact("g"), fact("h", c("a"))]);
  for (const branching of bothBranchings) {
    const result = planWith(State.empty(), schemas, goal, branching);
    assert.deepEqual(stepNames(result), ["Sx(a)", "Mk"]);
    assert.equal(result.plan.totalCost.value, 2);
  }
});

test("a step that re-adds a protected ground condition is not pruned (F2 ground)", () => {
  const state = State.fromFacts([gfact("p", "a"), gfact("fuel")]);
  const schemas = refreshDomain({
    name: "Refresh",
    pre: [fact("fuel")],
    add: [fact("p", c("a")), fact("q")],
    del: [fact("p", c("a")), fact("fuel")],
  });
  const goal = Goal.of([fact("p", c("a")), fact("s")]);
  for (const branching of bothBranchings) {
    const result = planWith(state, schemas, goal, branching);
    assert.deepEqual(stepNames(result), ["Refresh", "Op1"]);
    assert.equal(result.plan.totalCost.value, 2);
  }
});

test("a step that re-adds a protected condition through a binding is not pruned (F2 binding)", () => {
  // At probe time p(?y) only unifies with the protected p(a); the discharging branch binds
  // ?y to a and drops p(a) from protected.
  const state = State.fromFacts([gfact("p", "a"), gfact("r", "a"), gfact("fuel")]);
  const schemas = refreshDomain({
    name: "Refresh2",
    parameters: [v("y")],
    pre: [fact("fuel"), fact("r", v("y"))],
    add: [fact("p", v("y")), fact("q")],
    del: [fact("p", c("a")), fact("fuel")],
  });
  const goal = Goal.of([fact("p", c("a")), fact("s")]);
  for (const branching of bothBranchings) {
    const result = planWith(state, schemas, goal, branching);
    assert.deepEqual(stepNames(result), ["Refresh2(a)", "Op1"]);
    assert.equal(result.plan.totalCost.value, 2);
  }
});

// --- discharge enumeration, probed directly ---

function discharges(
  spec: SchemaSpec,
  open: Fact[],
  selected: Fact,
  protectedConditions: Fact[] = [],
  theta = Substitution.EMPTY,
): readonly DischargeBranch[] {
  const standardized = schema(spec).standardizeApart();
  const openWithout = open.filter((f) => f !== selected);
  // Open conditions in canonical order, then protected ones (offset by the open count).
  const order = [
    ...openWithout
      .map((_, i) => i)
      .sort((a, b) => compareCanonical(openWithout[a], openWithout[b])),
    ...protectedConditions
      .map((_, i) => i)
      .sort((a, b) => compareCanonical(protectedConditions[a], protectedConditions[b]))
      .map((i) => openWithout.length + i),
  ];
  const thetaPrime = plainAdds(standardized)
    .map((e) => unifyOrUndefined(selected, e, theta))
    .find((t) => t !== undefined);
  assert.ok(thetaPrime !== undefined);
  return [
    ...enumerateDischarges(order, standardized, thetaPrime, openWithout, protectedConditions, []),
  ].filter((branch) => branch.kind === "complete");
}
import { unifyFacts } from "../../src/unification/unify.ts";
import {
  c,
  fact,
  unwrap,
  v,
  planBackward as plan,
  backwardInit,
  type BackwardInit,
} from "../helpers.ts";
const unifyOrUndefined: typeof unifyFacts = unifyFacts;

const makeSpec: SchemaSpec = {
  name: "Make",
  parameters: [v("y")],
  pre: [fact("ready", v("y"))],
  add: [fact("p", v("y")), fact("q", v("y"))],
};

test("a free discharge forks: the discharging branch is pushed before the kept one", () => {
  const selected = fact("q", c("a"));
  const branches = discharges(makeSpec, [selected, fact("p", c("a"))], selected);
  assert.equal(branches.length, 2);
  assert.deepEqual(branches[0].discharged, [0]);
  assert.deepEqual(branches[1].discharged, []);
});

test("the protected walk follows the open walk in push order", () => {
  // Open [q, o(a)] (q selected), protected [p(a)]; the instance adds all three freely. Per
  // condition the discharge precedes the kept branch, so the product runs
  // discharge/discharge, discharge/kept, kept/discharge, kept/kept (open, protected).
  const addsAll: SchemaSpec = {
    name: "AddsAll",
    add: [fact("q"), fact("o", c("a")), fact("p", c("a"))],
  };
  const selected = fact("q");
  const branches = discharges(addsAll, [selected, fact("o", c("a"))], selected, [
    fact("p", c("a")),
  ]);
  assert.deepEqual(
    branches.map((b) => b.discharged),
    [[0, 1], [0], [1], []],
  );
});

test("a binding-introducing discharge keeps the not-discharged branch", () => {
  const selected = fact("q", c("a"));
  const branches = discharges(makeSpec, [fact("p", v("x")), selected], selected);
  assert.equal(branches.length, 2);
  assert.deepEqual(branches.map((b) => b.discharged.length).sort(), [0, 1]);
});

test("a binding match survives beside a free match for the same condition", () => {
  const act: SchemaSpec = {
    name: "Act",
    parameters: [v("y")],
    add: [fact("selectedFact"), fact("p", c("a")), fact("p", v("y"))],
    del: [fact("d", v("y"))],
  };
  const selected = fact("selectedFact");
  const branches = discharges(act, [selected, fact("p", c("a")), fact("d", c("c"))], selected);
  // Push order: free p(a), the binding p(?y) fork, then the not-discharged branch.
  assert.equal(branches.length, 3);
  assert.deepEqual(
    branches.map((b) => b.discharged.length),
    [1, 1, 0],
  );
  assert.ok(branches[0].theta.size < branches[1].theta.size);
});

test("a condition matching two binding effects forks once per effect plus not-discharged", () => {
  const twoBinders: SchemaSpec = {
    name: "ActTwoBinders",
    parameters: [v("y"), v("z")],
    add: [fact("selectedFact"), fact("p", v("y")), fact("p", v("z"))],
  };
  const selected = fact("selectedFact");
  const branches = discharges(twoBinders, [selected, fact("p", c("a"))], selected);
  assert.equal(branches.length, 3);
  assert.equal(branches.filter((b) => b.discharged.length === 1).length, 2);
  assert.equal(branches.filter((b) => b.discharged.length === 0).length, 1);
  // Design D3: the binding forks first, the not-discharged branch last.
  assert.equal(branches[2].discharged.length, 0);
});

test("branches from different effects with the same substitution collapse", () => {
  const dup: SchemaSpec = {
    name: "DupProbe",
    parameters: [v("y")],
    add: [fact("sel"), fact("p", c("a")), fact("p", v("y"))],
  };
  const selected = fact("sel");
  const branches = discharges(dup, [selected, fact("p", c("a")), fact("p", v("x"))], selected);
  // Uncollapsed there would be 9, one pair structurally identical. Collapsed: free + binding +
  // kept for p(a) (3 branches), then 3 + 2 + 3 for p(?x) under each of them.
  assert.equal(branches.length, 8);
  for (let i = 0; i < branches.length; i++) {
    for (let j = i + 1; j < branches.length; j++) {
      const same =
        branches[i].theta.equals(branches[j].theta) &&
        branches[i].discharged.join() === branches[j].discharged.join();
      assert.ok(!same, `branches ${i} and ${j} are identical`);
    }
  }
});

// --- condition selection ---

test("default selection picks the consumer regardless of goal order", () => {
  const tables = buildSelectionTables(woodcutterState(), firewoodSchemas());
  const forward = [fact("hasFirewood"), fact("felled", c("tree7"))];
  assert.deepEqual(selectConditions(forward, tables, false), [0]);
  assert.deepEqual(selectConditions([...forward].reverse(), tables, false), [1]);
});

test("branching selection returns every tied condition in canonical order", () => {
  const tables = buildSelectionTables(woodcutterState(), firewoodSchemas());
  const forward = [fact("hasFirewood"), fact("felled", c("tree7"))];
  assert.deepEqual(selectConditions(forward, tables, true), [1, 0]);
  assert.deepEqual(selectConditions([...forward].reverse(), tables, true), [0, 1]);
});

test("fewest candidates wins before any tie-break", () => {
  const tables = buildSelectionTables(woodcutterState(), firewoodSchemas());
  // mature/1 has 20 facts and 0 achievers; hasAxe has 1 achiever and no facts.
  assert.deepEqual(selectConditions([fact("mature", v("t")), fact("hasAxe")], tables, false), [1]);
});

test("the destroyers-first tie-break recovers the zed/alpha plan for both goal orders", () => {
  const schemas = schemaSet(
    { name: "MakeZed", pre: [fact("s")], add: [fact("zed")], del: [fact("m")] },
    { name: "MakeAlpha", pre: [fact("m")], add: [fact("alpha")] },
  );
  const state = State.fromFacts([gfact("s"), gfact("m")]);
  for (const order of [
    [fact("zed"), fact("alpha")],
    [fact("alpha"), fact("zed")],
  ]) {
    const result = success(plan(state, schemas, Goal.of(order)));
    assert.deepEqual(names(result), ["MakeAlpha", "MakeZed"]);
    assert.equal(result.plan.totalCost.value, 2);
  }
});

test("a goal reordered returns the same diagnostics in canonical order", () => {
  const conditions = [fact("hasFirewood"), fact("felled", c("tree7"))];
  const [a, b] = [conditions, [...conditions].reverse()].map((order) =>
    failure(
      plan(woodcutterState(), firewoodSchemas(), Goal.of(order), options({ maxIterations: 0 })),
    ),
  );
  assert.deepEqual(
    a.diagnostics.closestGoalSet.map(String),
    b.diagnostics.closestGoalSet.map(String),
  );
  assert.deepEqual(a.diagnostics.closestGoalSet.map(String), ["felled(tree7)", "hasFirewood"]);
});

test("branching over tied conditions recovers the two-regressions-deep plan", () => {
  const schemas = schemaSet(
    getAxe,
    chopLog,
    {
      name: "MakePlank",
      parameters: [v("log")],
      pre: [fact("log", v("log"))],
      add: [fact("plank", v("log"))],
    },
    {
      name: "MakeFirewood",
      parameters: [v("plank")],
      pre: [fact("plank", v("plank"))],
      add: [fact("hasFirewood")],
    },
  );
  const state = State.fromFacts([gfact("axeAvailable"), gfact("mature", "tree0")]);
  const goal = Goal.of([fact("hasFirewood"), fact("felled", c("tree0"))]);
  const result = success(plan(state, schemas, goal, options({ branchOverTiedConditions: true })));
  assert.deepEqual(names(result), ["GetAxe", "ChopLog", "MakePlank", "MakeFirewood"]);
  assert.deepEqual(result.plan.steps[1].arguments, [c("tree0")]);
  assert.deepEqual(result.plan.steps[2].arguments, [c("tree0")]);
  assert.equal(result.plan.totalCost.value, 8);
});

test("branching finds the same cost-7 plan in 25 nodes for all six goal orders", () => {
  const conditions = [fact("hasFirewood"), fact("felled", c("tree7")), fact("hasAxe")];
  const permutations = [
    [0, 1, 2],
    [0, 2, 1],
    [1, 0, 2],
    [1, 2, 0],
    [2, 0, 1],
    [2, 1, 0],
  ];
  for (const permutation of permutations) {
    const result = success(
      plan(
        woodcutterState(),
        firewoodSchemas(),
        Goal.of(permutation.map((i) => conditions[i])),
        options({ branchOverTiedConditions: true }),
      ),
    );
    assert.deepEqual(names(result), ["GetAxe", "ChopLog", "MakeFirewood"], `order ${permutation}`);
    assert.deepEqual(result.plan.steps[1].arguments, [c("tree7")]);
    assert.deepEqual(result.plan.steps[2].arguments, [c("tree7")]);
    assert.equal(result.plan.totalCost.value, 7);
    assert.equal(result.diagnostics.nodesExpanded, 25, `order ${permutation}`);
  }
});

test("a computed cost is estimated while searching and re-evaluated at extraction", () => {
  let evaluations = 0;
  const chop = unwrap(
    OperatorSchema.create({
      name: "ChopLog",
      parameters: [v("tree")],
      preconditions: [fact("mature", v("tree"))],
      addList: [fact("log", v("tree"))],
      cost: ActionCost.computed(() => {
        evaluations++;
        return cost(3);
      }),
    }),
  );
  const set = unwrap(SchemaSet.create([chop]));
  const result = success(
    plan(State.fromFacts([gfact("mature", "oak3")]), set, Goal.of([fact("log", c("oak3"))])),
  );
  assert.equal(result.plan.totalCost.value, 3);
  assert.ok(evaluations >= 2, "evaluated once at instantiation and once at extraction");
});

test("a goal of 150,000 conditions already satisfied takes the fast path without throwing", () => {
  const facts = Array.from({ length: 150_000 }, (_, i) => gfact("f", `n${i}`));
  const goal = Goal.of(facts.map((f) => f.toFact()));
  const result = success(plan(State.fromFacts(facts), schemaSet(), goal));
  assert.equal(result.diagnostics.nodesExpanded, 0);
});

test("a goal of 150,000 conditions with one missing exhausts without throwing", () => {
  const facts = Array.from({ length: 150_000 }, (_, i) => gfact("f", `n${i}`));
  const goal = Goal.of([...facts.map((f) => f.toFact()), fact("missing")]);
  const f = failure(plan(State.fromFacts(facts), schemaSet(), goal));
  assert.equal(f.failureKind, "searchExhausted");
});

test("branching recovers a plan cheaper than any pre-epic goal order found", () => {
  const schemas = schemaSet(
    {
      name: "S0",
      parameters: [v("x0")],
      add: [fact("r", v("x0")), fact("r"), fact("t", v("x0"))],
    },
    {
      name: "S1",
      parameters: [v("x0")],
      pre: [fact("r", v("x0"))],
      add: [fact("p", v("x0")), fact("q", c("a"))],
    },
    {
      name: "S2",
      pre: [fact("t", c("b")), fact("q", c("b"))],
      add: [fact("r"), fact("r", c("a"))],
      del: [fact("t")],
    },
    { name: "S3", add: [fact("p"), fact("q", c("b"))], del: [fact("t", c("c"))] },
    { name: "S4", pre: [fact("t", c("a"))], add: [fact("p"), fact("t", c("a"))] },
  );
  const goal = Goal.of([fact("r"), fact("q"), fact("t", v("g0"))]);
  const result = success(
    plan(
      State.fromFacts([gfact("q")]),
      schemas,
      goal,
      options({ maxPlanLength: 6, branchOverTiedConditions: true }),
    ),
  );
  assert.deepEqual(names(result), ["S0", "S4"]);
  assert.deepEqual(result.plan.steps[0].arguments, [c("a")]);
  assert.equal(result.plan.totalCost.value, 2);
  assert.equal(result.diagnostics.nodesExpanded, 10);
});
