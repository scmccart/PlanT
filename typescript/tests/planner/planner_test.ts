import assert from "node:assert/strict";
import { State } from "../../src/fact_store/state.ts";
import { Cost } from "../../src/planner/cost.ts";
import { Goal } from "../../src/planner/goal.ts";
import { PlannerOptions } from "../../src/planner/options.ts";
import {
  buildSelectionTables,
  enumerateDischarges,
  plan,
  type PlanningFailure,
  type PlanningOutcome,
  type PlanningSuccess,
  selectConditions,
} from "../../src/planner/planner.ts";
import { ActionCost, OperatorSchema } from "../../src/planner/schema.ts";
import { SchemaSet } from "../../src/planner/schema_set.ts";
import { compareCanonical, Fact, GroundFact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import { Constant, type Term, Variable } from "../../src/unification/term.ts";

function unwrap<T, E extends { toString(): string }>(r: Result<T, E>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error}`);
  return r.value;
}
const c = (s: string) => unwrap(Constant.string(s));
const v = (name: string) => unwrap(Variable.create(name));
const cost = (n: number) => unwrap(Cost.create(n));
const fact = (functor: string, ...args: Term[]) => unwrap(Fact.create(functor, args));
const gfact = (functor: string, ...args: string[]) =>
  unwrap(GroundFact.create(functor, args.map(c)));

interface SchemaSpec {
  name: string;
  parameters?: Variable[];
  pre?: Fact[];
  add?: Fact[];
  del?: Fact[];
  cost?: number;
}
const schema = (spec: SchemaSpec) =>
  unwrap(OperatorSchema.create({
    name: spec.name,
    parameters: spec.parameters,
    preconditions: spec.pre,
    addList: spec.add,
    deleteList: spec.del,
    cost: ActionCost.static(cost(spec.cost ?? 1)),
  }));
const schemaSet = (...specs: SchemaSpec[]) => unwrap(SchemaSet.create(specs.map(schema)));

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
const names = (s: PlanningSuccess) => s.plan.steps.map((step) => step.schemaName);
const options = (init: Parameters<typeof PlannerOptions.create>[0]) =>
  unwrap(PlannerOptions.create(init));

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
const firewoodSchemas = () => schemaSet(getAxe, chopLog, makeFirewood);
const firewoodState = () =>
  State.fromFacts([gfact("mature", "oak3"), gfact("mature", "birch7"), gfact("axeAvailable")]);
const firewoodGoal = () => Goal.of([fact("hasFirewood")]);
// Descending by rendering puts oak3 before birch7, pinning candidate order the way a host would.
const preferOak3 = (a: GroundFact, b: GroundFact) =>
  a.toString() < b.toString() ? 1 : a.toString() > b.toString() ? -1 : 0;

function woodcutterState(): State {
  const facts = Array.from({ length: 20 }, (_, i) => gfact("mature", `tree${i}`));
  facts.push(gfact("axeAvailable"));
  return State.fromFacts(facts);
}

Deno.test("firewood worked trace yields the exact plan at cost 7 in 6 expansions", () => {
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

Deno.test("the plan's goal is the goal that was asked for", () => {
  const goal = firewoodGoal();
  assert.ok(success(plan(firewoodState(), firewoodSchemas(), goal)).plan.goal.equals(goal));
});

Deno.test("an empty goal returns the empty plan at cost 0 with zero expansions", () => {
  const result = success(plan(State.empty(), schemaSet(), Goal.of([])));
  assert.ok(result.plan.isEmpty);
  assert.equal(result.plan.totalCost.value, 0);
  assert.equal(result.diagnostics.nodesExpanded, 0);
});

Deno.test("a goal already satisfied returns the empty plan with zero expansions", () => {
  const result = success(
    plan(State.fromFacts([gfact("hasFirewood")]), schemaSet(), firewoodGoal()),
  );
  assert.ok(result.plan.isEmpty);
  assert.equal(result.plan.totalCost.value, 0);
  assert.equal(result.diagnostics.nodesExpanded, 0);
  assert.equal(result.diagnostics.closestGoalSet.length, 0);
});

Deno.test("a goal satisfied under bindings is also on the fast path", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const result = success(plan(state, firewoodSchemas(), Goal.of([fact("mature", v("t"))])));
  assert.equal(result.diagnostics.nodesExpanded, 0);
});

Deno.test("identical inputs produce identical plans and node counts twice", () => {
  const run = () => success(plan(firewoodState(), firewoodSchemas(), firewoodGoal()));
  const first = run();
  const second = run();
  assert.ok(first.plan.equals(second.plan));
  assert.equal(first.diagnostics.nodesExpanded, second.diagnostics.nodesExpanded);
});

Deno.test("plan steps carry the ground bindings the search chose", () => {
  const result = success(
    plan(firewoodState(), firewoodSchemas(), Goal.of([fact("log", v("any"))])),
  );
  const chop = result.plan.steps.find((s) => s.schemaName === "ChopLog");
  assert.ok(chop !== undefined);
  assert.ok([c("oak3"), c("birch7")].some((t) => t.equals(chop.arguments[0])));
});

Deno.test("a clobbering branch is pruned in favor of the non-clobbering operator", () => {
  const schemas = schemaSet(
    { name: "MakeUnsafe", add: [fact("safe")], del: [fact("mature", c("oak3"))] },
    { name: "MakeSafe", add: [fact("safe")] },
  );
  const goal = Goal.of([fact("safe"), fact("mature", c("oak3"))]);
  const result = success(plan(State.fromFacts([gfact("mature", "oak3")]), schemas, goal));
  assert.deepEqual(names(result), ["MakeSafe"]);
});

// --- failures ---

Deno.test("an unsatisfiable goal with no schemas exhausts the search", () => {
  const f = failure(plan(State.empty(), schemaSet(), firewoodGoal()));
  assert.equal(f.failureKind, "searchExhausted");
  assert.equal(f.ungrounded, undefined);
});

Deno.test("a goal with no applicable schema exhausts the search without a length-cap flag", () => {
  const f = failure(plan(firewoodState(), firewoodSchemas(), Goal.of([fact("hasWings")])));
  assert.equal(f.failureKind, "searchExhausted");
  assert.equal(f.diagnostics.planLengthBoundPruned, false);
});

Deno.test("a tiny iteration limit reaches the iteration limit with diagnostics", () => {
  const f = failure(
    plan(State.empty(), firewoodSchemas(), firewoodGoal(), options({ maxIterations: 1 })),
  );
  assert.equal(f.failureKind, "iterationLimitReached");
  assert.equal(f.diagnostics.nodesExpanded, 1);
  assert.ok(f.diagnostics.closestGoalSet.length > 0);
});

Deno.test("maxIterations 0 fails before any expansion; a null bound searches to exhaustion", () => {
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

Deno.test("an unpinned existential goal fails with ungroundPlanStep naming schema and parameter", () => {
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

Deno.test("a cheaper unground solution is skipped for a later groundable one", () => {
  const state = State.fromFacts([gfact("hasMap"), gfact("known", "a")]);
  const result = success(
    plan(state, schemaSet(explore, visitKnown), Goal.of([fact("visited", v("s"))])),
  );
  assert.deepEqual(names(result), ["VisitKnown"]);
  assert.deepEqual(result.plan.steps[0].arguments, [c("a")]);
  assert.equal(result.plan.totalCost.value, 5);
});

Deno.test("a bound tripped after a skipped unground solution carries no payload", () => {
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

Deno.test("one chop serves two goal conditions, for both goal orders, in 7 expansions", () => {
  const conditions = [fact("hasFirewood"), fact("felled", c("tree7"))];
  const results = [conditions, [...conditions].reverse()].map((order) =>
    success(plan(woodcutterState(), firewoodSchemas(), Goal.of(order)))
  );
  for (const result of results) {
    assert.deepEqual(names(result), ["GetAxe", "ChopLog", "MakeFirewood"]);
    assert.deepEqual(result.plan.steps[1].arguments, [c("tree7")]);
    assert.deepEqual(result.plan.steps[2].arguments, [c("tree7")]);
    assert.equal(result.plan.totalCost.value, 7);
    assert.equal(result.diagnostics.nodesExpanded, 7);
  }
  assert.deepEqual(
    results[0].plan.steps.map(String),
    results[1].plan.steps.map(String),
  );
});

Deno.test("a reused step is charged once", () => {
  const goal = Goal.of([fact("felled", c("tree1")), fact("felled", c("tree2"))]);
  const result = success(plan(woodcutterState(), firewoodSchemas(), goal));
  assert.equal(result.plan.steps.length, 3);
  assert.equal(result.plan.totalCost.value, 10);
  assert.equal(names(result).filter((n) => n === "GetAxe").length, 1);
  const chopped = result.plan.steps.filter((s) => s.schemaName === "ChopLog")
    .map((s) => s.arguments[0].toString()).sort();
  assert.deepEqual(chopped, ["tree1", "tree2"]);
});

Deno.test("a forced binding does not destroy the only plan (Make(?y) counterexample)", () => {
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

Deno.test("the free match does not suppress the binding fork (Act(?y) counterexample)", () => {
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

Deno.test("an instance that re-adds what it deletes is not pruned", () => {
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

// --- discharge enumeration, probed directly ---

function discharges(spec: SchemaSpec, open: Fact[], selected: Fact, theta = Substitution.EMPTY) {
  const standardized = schema(spec).standardizeApart();
  const openWithout = open.filter((f) => f !== selected);
  const order = openWithout.map((_, i) => i).sort((a, b) =>
    compareCanonical(openWithout[a], openWithout[b])
  );
  const thetaPrime = standardized.addList
    .map((e) => unifyOrUndefined(selected, e, theta))
    .find((t) => t !== undefined);
  assert.ok(thetaPrime !== undefined);
  return enumerateDischarges(order, standardized, thetaPrime, openWithout);
}
import { unifyFacts } from "../../src/unification/unify.ts";
const unifyOrUndefined = unifyFacts;

const makeSpec: SchemaSpec = {
  name: "Make",
  parameters: [v("y")],
  pre: [fact("ready", v("y"))],
  add: [fact("p", v("y")), fact("q", v("y"))],
};

Deno.test("a free discharge produces one branch, not two", () => {
  const selected = fact("q", c("a"));
  const branches = discharges(makeSpec, [selected, fact("p", c("a"))], selected);
  assert.equal(branches.length, 1);
  assert.deepEqual(branches[0].discharged, [0]);
});

Deno.test("a binding-introducing discharge keeps the not-discharged branch", () => {
  const selected = fact("q", c("a"));
  const branches = discharges(makeSpec, [fact("p", v("x")), selected], selected);
  assert.equal(branches.length, 2);
  assert.deepEqual(branches.map((b) => b.discharged.length).sort(), [0, 1]);
});

Deno.test("a binding match survives beside a free match for the same condition", () => {
  const act: SchemaSpec = {
    name: "Act",
    parameters: [v("y")],
    add: [fact("selectedFact"), fact("p", c("a")), fact("p", v("y"))],
    del: [fact("d", v("y"))],
  };
  const selected = fact("selectedFact");
  const branches = discharges(act, [selected, fact("p", c("a")), fact("d", c("c"))], selected);
  // Free p(a) first, then the binding p(?y) fork; no not-discharged branch for p(a).
  assert.equal(branches.length, 2);
  assert.ok(branches.every((b) => b.discharged.length === 1));
  assert.ok(branches[0].theta.size < branches[1].theta.size);
});

Deno.test("a condition matching two binding effects forks once per effect plus not-discharged", () => {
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
});

Deno.test("branches from different effects with the same substitution collapse", () => {
  const dup: SchemaSpec = {
    name: "DupProbe",
    parameters: [v("y")],
    add: [fact("sel"), fact("p", c("a")), fact("p", v("y"))],
  };
  const selected = fact("sel");
  const branches = discharges(dup, [selected, fact("p", c("a")), fact("p", v("x"))], selected);
  // Uncollapsed there would be 6, one pair structurally identical.
  assert.equal(branches.length, 5);
  for (let i = 0; i < branches.length; i++) {
    for (let j = i + 1; j < branches.length; j++) {
      const same = branches[i].theta.equals(branches[j].theta) &&
        branches[i].discharged.join() === branches[j].discharged.join();
      assert.ok(!same, `branches ${i} and ${j} are identical`);
    }
  }
});

// --- condition selection ---

Deno.test("default selection picks the consumer regardless of goal order", () => {
  const tables = buildSelectionTables(woodcutterState(), firewoodSchemas());
  const forward = [fact("hasFirewood"), fact("felled", c("tree7"))];
  assert.deepEqual(selectConditions(forward, tables, false), [0]);
  assert.deepEqual(selectConditions([...forward].reverse(), tables, false), [1]);
});

Deno.test("branching selection returns every tied condition in canonical order", () => {
  const tables = buildSelectionTables(woodcutterState(), firewoodSchemas());
  const forward = [fact("hasFirewood"), fact("felled", c("tree7"))];
  assert.deepEqual(selectConditions(forward, tables, true), [1, 0]);
  assert.deepEqual(selectConditions([...forward].reverse(), tables, true), [0, 1]);
});

Deno.test("fewest candidates wins before any tie-break", () => {
  const tables = buildSelectionTables(woodcutterState(), firewoodSchemas());
  // mature/1 has 20 facts and 0 achievers; hasAxe has 1 achiever and no facts.
  assert.deepEqual(selectConditions([fact("mature", v("t")), fact("hasAxe")], tables, false), [1]);
});

Deno.test("the destroyers-first tie-break recovers the zed/alpha plan for both goal orders", () => {
  const schemas = schemaSet(
    { name: "MakeZed", pre: [fact("s")], add: [fact("zed")], del: [fact("m")] },
    { name: "MakeAlpha", pre: [fact("m")], add: [fact("alpha")] },
  );
  const state = State.fromFacts([gfact("s"), gfact("m")]);
  for (const order of [[fact("zed"), fact("alpha")], [fact("alpha"), fact("zed")]]) {
    const result = success(plan(state, schemas, Goal.of(order)));
    assert.deepEqual(names(result), ["MakeAlpha", "MakeZed"]);
    assert.equal(result.plan.totalCost.value, 2);
  }
});

Deno.test("a goal reordered returns the same diagnostics in canonical order", () => {
  const conditions = [fact("hasFirewood"), fact("felled", c("tree7"))];
  const [a, b] = [conditions, [...conditions].reverse()].map((order) =>
    failure(
      plan(
        woodcutterState(),
        firewoodSchemas(),
        Goal.of(order),
        options({ maxIterations: 0 }),
      ),
    )
  );
  assert.deepEqual(
    a.diagnostics.closestGoalSet.map(String),
    b.diagnostics.closestGoalSet.map(String),
  );
  assert.deepEqual(a.diagnostics.closestGoalSet.map(String), ["felled(tree7)", "hasFirewood"]);
});

Deno.test("branching over tied conditions recovers the two-regressions-deep plan", () => {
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

Deno.test("branching finds the same cost-7 plan in 25 nodes for all six goal orders", () => {
  const conditions = [fact("hasFirewood"), fact("felled", c("tree7")), fact("hasAxe")];
  const permutations = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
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

Deno.test("a computed cost is estimated while searching and re-evaluated at extraction", () => {
  let evaluations = 0;
  const chop = unwrap(OperatorSchema.create({
    name: "ChopLog",
    parameters: [v("tree")],
    preconditions: [fact("mature", v("tree"))],
    addList: [fact("log", v("tree"))],
    cost: ActionCost.computed(() => {
      evaluations++;
      return cost(3);
    }),
  }));
  const set = unwrap(SchemaSet.create([chop]));
  const result = success(
    plan(State.fromFacts([gfact("mature", "oak3")]), set, Goal.of([fact("log", c("oak3"))])),
  );
  assert.equal(result.plan.totalCost.value, 3);
  assert.ok(evaluations >= 2, "evaluated once at instantiation and once at extraction");
});

Deno.test("a goal of 150,000 conditions already satisfied takes the fast path without throwing", () => {
  const facts = Array.from({ length: 150_000 }, (_, i) => gfact("f", `n${i}`));
  const goal = Goal.of(facts.map((f) => f.toFact()));
  const result = success(plan(State.fromFacts(facts), schemaSet(), goal));
  assert.equal(result.diagnostics.nodesExpanded, 0);
});

Deno.test("a goal of 150,000 conditions with one missing exhausts without throwing", () => {
  const facts = Array.from({ length: 150_000 }, (_, i) => gfact("f", `n${i}`));
  const goal = Goal.of([...facts.map((f) => f.toFact()), fact("missing")]);
  const f = failure(plan(State.fromFacts(facts), schemaSet(), goal));
  assert.equal(f.failureKind, "searchExhausted");
});

Deno.test("branching recovers a plan cheaper than any pre-epic goal order found", () => {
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
  assert.equal(result.diagnostics.nodesExpanded, 8);
});
