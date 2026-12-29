import { test } from "node:test";
import assert from "node:assert/strict";
import fc from "fast-check";
import { State } from "../../src/fact_store/state.ts";
import { Cost } from "../../src/planner/cost.ts";
import { Goal } from "../../src/planner/goal.ts";
import { PlannerOptions } from "../../src/planner/options.ts";
import {
  backwardOptions,
  checkNogoods,
  expandNode,
  extractSolution,
  newSearch,
  type Nogood,
  type PlanningOutcome,
  probeClobber,
  pushNode,
  regressMove,
  resolveMove,
  type Search,
  type SearchNode,
} from "../../src/planner/planner.ts";
import { buildSelectionTables } from "../../src/planner/planner.ts";
import { ActionCost, OperatorSchema } from "../../src/planner/schema.ts";
import { SchemaSet } from "../../src/planner/schema_set.ts";
import { type Fact, GroundFact } from "../../src/unification/fact.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import type { Term, Variable } from "../../src/unification/term.ts";
import { unifyFacts, unifyTerms } from "../../src/unification/unify.ts";
import { factPair, variableHeavyTerm } from "../unification/arbitraries.ts";
import {
  c,
  fact,
  unwrap,
  v,
  planBackward as plan,
  backwardInit,
  type BackwardInit,
} from "../helpers.ts";

const cost = (n: number): Cost => unwrap(Cost.create(n));
const gfact = (functor: string, ...args: string[]): GroundFact =>
  unwrap(GroundFact.create(functor, args.map(c)));
const schema = (
  name: string,
  spec: { params?: Variable[]; pre?: Fact[]; add?: Fact[]; del?: Fact[]; cost?: number },
): OperatorSchema =>
  unwrap(
    OperatorSchema.create({
      name,
      parameters: spec.params,
      preconditions: spec.pre,
      addList: spec.add,
      deleteList: spec.del,
      cost: ActionCost.static(cost(spec.cost ?? 1)),
    }),
  );
const schemaSet = (...schemas: OperatorSchema[]): SchemaSet => unwrap(SchemaSet.create(schemas));
const options = (init: BackwardInit = {}): PlannerOptions =>
  unwrap(PlannerOptions.create(backwardInit(init)));
// The counts below are those of one pass; a goal with no plan takes several under default options.
const FIRST_PASS = options({ maxSelectionRevisits: 0 });
const unify = (a: Term, b: Term, theta = Substitution.EMPTY): Substitution => {
  const r = unifyTerms(a, b, theta);
  assert.ok(r !== undefined);
  return r;
};
const constrain = (deleted: Fact, needed: Fact): Nogood => {
  const probe = probeClobber(deleted, needed, Substitution.EMPTY);
  assert.equal(probe.kind, "constrain");
  if (probe.kind !== "constrain") throw new Error("unreachable");
  return probe.nogood;
};
const sameNogood = (a: Nogood, b: Nogood): boolean =>
  a.deleted.equals(b.deleted) && a.needed.equals(b.needed);

function drain(search: Search): SearchNode[] {
  const nodes: SearchNode[] = [];
  while (search.heap.size > 0) nodes.push(search.heap.pop());
  return nodes.sort((a, b) => a.sequence - b.sequence);
}
function node(parts: Partial<SearchNode> & Pick<SearchNode, "open">): SearchNode {
  return {
    protected: [],
    theta: Substitution.EMPTY,
    plan: undefined,
    g: 0,
    nogoods: [],
    revisits: 0,
    f: 0,
    sequence: 0,
    ...parts,
  };
}

// --- the probe ---

test("probe: zero-argument facts are only noClobber or prune", () => {
  const t = Substitution.EMPTY;
  assert.equal(probeClobber(fact("d"), fact("e"), t).kind, "noClobber");
  assert.equal(probeClobber(fact("d"), fact("d"), t).kind, "prune");
});

test("probe: one-argument facts take all three outcomes", () => {
  const t = Substitution.EMPTY;
  assert.equal(probeClobber(fact("d", c("a")), fact("d", c("b")), t).kind, "noClobber");
  assert.equal(probeClobber(fact("d", c("a")), fact("d", c("a")), t).kind, "prune");
  const probe = probeClobber(fact("d", v("x")), fact("d", c("a")), t);
  assert.equal(probe.kind, "constrain");
  if (probe.kind === "constrain") {
    assert.ok(probe.nogood.deleted.equals(fact("d", v("x"))));
    assert.ok(probe.nogood.needed.equals(fact("d", c("a"))));
  }
});

test("probe: two-argument facts take all three outcomes", () => {
  const t = Substitution.EMPTY;
  assert.equal(
    probeClobber(fact("p", c("a"), c("b")), fact("p", c("a"), c("c")), t).kind,
    "noClobber",
  );
  assert.equal(probeClobber(fact("p", c("a"), c("b")), fact("p", c("a"), c("b")), t).kind, "prune");
  assert.equal(
    probeClobber(fact("p", v("x"), v("y")), fact("p", c("a"), c("b")), t).kind,
    "constrain",
  );
});

test("probe: a binding already in theta makes the facts identical", () => {
  const theta = unify(v("x"), c("a"));
  assert.equal(probeClobber(fact("d", v("x")), fact("d", c("a")), theta).kind, "prune");
  assert.equal(probeClobber(fact("d", v("x")), fact("d", c("b")), theta).kind, "noClobber");
});

test("property: unifyFacts returns theta itself exactly when no binding is added", () => {
  fc.assert(
    fc.property(
      fc.array(factPair(variableHeavyTerm), { maxLength: 4 }),
      factPair(variableHeavyTerm),
      (priors, [a, b]) => {
        let theta = Substitution.EMPTY;
        for (const [pa, pb] of priors) theta = unifyFacts(pa, pb, theta) ?? theta;
        const r = unifyFacts(a, b, theta);
        if (r === undefined) return;
        assert.equal(r === theta, r.size === theta.size, "identity iff no new binding");
        if (r === theta) {
          assert.ok(theta.applyFact(a).equals(theta.applyFact(b)), "identical after walking");
        }
      },
    ),
    { numRuns: 256 },
  );
});

// --- the check ---

test("check: a var-var nogood is settled, pending, or violated", () => {
  const nogood = constrain(fact("p", v("a")), fact("p", v("b")));
  const settled = unify(v("b"), c("y"), unify(v("a"), c("x")));
  assert.deepEqual(checkNogoods([nogood], settled), []);
  assert.equal(checkNogoods([nogood], Substitution.EMPTY)?.length, 1);
  assert.equal(checkNogoods([nogood], unify(v("a"), v("b"))), undefined);
});

test("check: a settled nogood is dropped and a pending one kept, in order", () => {
  const settledSource = constrain(fact("d", v("x")), fact("d", c("q")));
  const pendingSource = constrain(fact("e", v("y")), fact("e", c("r")));
  const theta = unify(v("x"), c("not-q"));
  const pending = checkNogoods([settledSource, pendingSource], theta);
  assert.ok(pending !== undefined);
  assert.equal(pending.length, 1);
  assert.ok(sameNogood(pending[0], pendingSource));
});

test("check: an equivalent duplicate is dropped keeping the first", () => {
  const a = constrain(fact("p", v("x")), fact("p", c("q")));
  const duplicate = constrain(fact("p", v("y")), fact("p", c("q")));
  const other = constrain(fact("p", v("z")), fact("p", c("q")));
  const theta = unify(v("y"), v("x")); // y aliases x, so a and duplicate walk identically
  const pending = checkNogoods([a, duplicate, other], theta);
  assert.ok(pending !== undefined);
  assert.equal(pending.length, 2);
  assert.ok(sameNogood(pending[0], a));
  assert.ok(sameNogood(pending[1], other));
});

test("check: pairwise non-equivalent nogoods all survive", () => {
  const nogoods = [
    constrain(fact("p", v("x")), fact("p", c("q"))),
    constrain(fact("r", v("y")), fact("r", c("q"))),
    constrain(fact("s", v("z")), fact("s", c("q"))),
  ];
  const pending = checkNogoods(nogoods, Substitution.EMPTY);
  assert.ok(pending !== undefined);
  assert.equal(pending.length, 3);
  pending.forEach((kept, i) => {
    assert.ok(sameNogood(kept, nogoods[i]));
  });
});

// --- the chain domain: pending lists stay linear in depth ---

test("nogood chain: pending lists stay linear, not quadratic, in depth", () => {
  const POP_BOUND = 60;
  const state = State.fromFacts([gfact("p0", "b"), gfact("p0", "c"), gfact("p2", "b")]);
  const schemas = schemaSet(
    schema("S0", { add: [fact("p2", c("a")), fact("p0", c("b"))], cost: 2 }),
    schema("S2", {
      params: [v("x")],
      pre: [fact("p0", v("x")), fact("p2", v("z"))],
      add: [fact("p2", v("z"))],
      del: [fact("p0", v("z")), fact("p2", v("x"))],
      cost: 2,
    }),
  );
  const goal = Goal.of([fact("p2", c("c"))]);
  const opts = backwardOptions(options());
  const tables = buildSelectionTables(state, schemas);
  const search = newSearch(goal);
  search.revisitLimit = 0;
  pushNode(search, opts, state, {
    open: goal.conditions,
    protected: [],
    theta: Substitution.EMPTY,
    plan: undefined,
    g: 0,
    nogoods: [],
    revisits: 0,
  });
  let maxPending = 0;
  for (let pops = 0; pops < POP_BOUND && search.heap.size > 0; pops++) {
    const popped = search.heap.pop();
    maxPending = Math.max(maxPending, popped.nogoods.length);
    if (popped.open.length === 0) continue;
    expandNode(popped, state, schemas, opts, tables, search, 0);
  }
  assert.ok(maxPending <= POP_BOUND, `largest pending list ${maxPending} is not linear`);
  assert.ok(maxPending * 4 < (POP_BOUND * (POP_BOUND - 1)) / 2, `${maxPending} looks quadratic`);
});

// --- moves consume no sequence number when the child is violated ---

test("a violated resolve child consumes no sequence number", () => {
  const nogood = constrain(fact("d", v("x")), fact("d", c("a")));
  const state = State.fromFacts([gfact("d", "a"), gfact("d", "b"), gfact("d", "c")]);
  const condition = fact("d", v("x"));
  const search = newSearch(Goal.of([condition]));
  resolveMove(
    node({ open: [condition], nogoods: [nogood] }),
    condition,
    [],
    state,
    [],
    backwardOptions(options()),
    search,
    0,
  );
  const children = drain(search);
  assert.equal(children.length, 2, "binding ?x to a is violated and not pushed");
  assert.deepEqual(
    children.map((child) => child.sequence),
    [0, 1],
  );
  for (const child of children) assert.deepEqual(child.nogoods, []);
});

test("a violated regress child also consumes no sequence number", () => {
  const schemas = schemaSet(schema("Act", { add: [fact("achieved")] }));
  const condition = fact("wants");
  const nogood = { deleted: fact("d", c("a")), needed: fact("d", c("a")) };
  const search = newSearch(Goal.of([condition]));
  regressMove(
    node({ open: [condition], nogoods: [nogood] }),
    fact("achieved"),
    [],
    State.empty(),
    schemas,
    backwardOptions(options()),
    search,
    0,
  );
  assert.equal(search.heap.size, 0);
  assert.equal(search.sequence, 0);
});

// --- a binding-introducing match survives, one child carries a pending nogood ---

test("free and binding discharges both survive; only the free one carries a nogood", () => {
  const act = schema("Act", {
    params: [v("y")],
    add: [fact("selectedFact"), fact("p", c("a")), fact("p", v("y"))],
    del: [fact("d", v("y"))],
  });
  const selected = fact("selectedFact");
  const open = [selected, fact("p", c("a")), fact("d", c("c"))];
  const search = newSearch(Goal.of(open));
  regressMove(
    node({ open }),
    selected,
    open.slice(1),
    State.empty(),
    schemaSet(act),
    backwardOptions(options()),
    search,
    0,
  );
  const children = drain(search);
  // Push order (design D1/D3): free discharge, binding discharge, then the kept branch.
  assert.equal(children.length, 3);
  for (const child of children) {
    assert.ok(child.open.some((f) => f.functor === "d"));
  }
  assert.ok(!children[0].open.some((f) => f.functor === "p"));
  assert.ok(!children[1].open.some((f) => f.functor === "p"));
  assert.ok(children[2].open.some((f) => f.functor === "p"));
  // The free and kept branches leave ?y unbound, so d(?y) vs d(c) stays merely unifiable and each
  // carries a nogood; the binding branch's ?y -> a rules the collision out.
  assert.deepEqual(
    children.map((child) => child.nogoods.length),
    [1, 0, 1],
  );
});

// --- protected conditions in the regress move (design D2) ---

test("a discharged protected condition is not probed, but a kept one is", () => {
  // Refresh deletes p(a) and adds it back. With p(a) protected, the discharging branch drops it
  // from protected (not moved to open) and is not probed; the kept branch is probed, the delete
  // is identical to the protected fact, and it is pruned.
  const refresh = schema("Refresh", {
    add: [fact("p", c("a")), fact("q")],
    del: [fact("p", c("a"))],
  });
  const selected = fact("q");
  const search = newSearch(Goal.of([selected]));
  regressMove(
    node({ open: [selected], protected: [fact("p", c("a"))] }),
    selected,
    [],
    State.empty(),
    schemaSet(refresh),
    backwardOptions(options()),
    search,
    0,
  );
  const children = drain(search);
  assert.equal(children.length, 1, "only the discharging branch survives");
  assert.equal(children[0].protected.length, 0);
  assert.equal(children[0].open.length, 0);
});

// --- the pending-at-solution invariant ---

test("a groundable solution carrying a pending nogood is a planner bug", () => {
  const solution = node({
    open: [],
    plan: {
      schema: schema("Act", { add: [fact("done")] }),
      next: undefined,
      length: 1,
    },
    nogoods: [{ deleted: fact("d", c("a")), needed: fact("d", c("b")) }],
  });
  assert.throws(
    () => extractSolution(solution, Goal.of([fact("done")]), State.empty()),
    /Planner bug: .*pending nogood/,
  );
});

// --- the corpus/Soundness scenarios, end to end ---

const woodcutterSchemas = (): SchemaSet =>
  schemaSet(
    schema("GetAxe", { pre: [fact("axeAvailable")], add: [fact("hasAxe")], cost: 2 }),
    schema("ChopLog", {
      params: [v("tree")],
      pre: [fact("mature", v("tree")), fact("hasAxe")],
      add: [fact("log", v("tree")), fact("felled", v("tree"))],
      del: [fact("mature", v("tree"))],
      cost: 4,
    }),
    schema("MakeFirewood", {
      params: [v("log")],
      pre: [fact("log", v("log"))],
      add: [fact("hasFirewood")],
    }),
  );

function expectPlan(
  outcome: PlanningOutcome,
  steps: string[] | undefined,
  length: number,
  totalCost: number,
  nodes: number,
): void {
  assert.equal(outcome.kind, "success", outcome.kind === "failure" ? String(outcome) : "");
  if (outcome.kind !== "success") return;
  if (steps !== undefined) assert.deepEqual(outcome.plan.steps.map(String), steps);
  assert.equal(outcome.plan.steps.length, length);
  assert.equal(outcome.plan.totalCost.value, totalCost);
  assert.equal(outcome.diagnostics.nodesExpanded, nodes);
}
function expectExhausted(outcome: PlanningOutcome, nodes: number): void {
  assert.equal(outcome.kind, "failure");
  if (outcome.kind !== "failure") return;
  assert.equal(outcome.failureKind, "searchExhausted");
  assert.equal(outcome.diagnostics.nodesExpanded, nodes);
}

test("clobber-prune-survives-step-reuse: a nogood lets the branch survive (7 nodes)", () => {
  const facts = Array.from({ length: 20 }, (_, i) => gfact("mature", `tree${i}`));
  const state = State.fromFacts([...facts, gfact("axeAvailable")]);
  const outcome = plan(
    state,
    woodcutterSchemas(),
    Goal.of([fact("hasFirewood"), fact("mature", c("tree7"))]),
  );
  expectPlan(outcome, undefined, 3, 7, 7);
  if (outcome.kind === "success") {
    assert.equal(outcome.plan.validate(state).kind, "valid");
    assert.ok(!outcome.plan.steps.some((s) => s.arguments.some((a) => a.equals(c("tree7")))));
  }
});

test("clobber-must-equal-still-prunes: the only tree turns the nogood into a violation (6 nodes)", () => {
  const state = State.fromFacts([gfact("mature", "tree0"), gfact("axeAvailable")]);
  expectExhausted(
    plan(
      state,
      woodcutterSchemas(),
      Goal.of([fact("hasFirewood"), fact("mature", c("tree0"))]),
      FIRST_PASS,
    ),
    6,
  );
});

test("clobber-multi-argument: Cut(a, c) survives a whole-fact nogood (4 nodes)", () => {
  const cut = schema("Cut", {
    params: [v("x"), v("y")],
    pre: [fact("link", v("x"), v("y"))],
    add: [fact("done")],
    del: [fact("link", v("x"), v("y"))],
  });
  const state = State.fromFacts([gfact("link", "a", "b"), gfact("link", "a", "c")]);
  expectPlan(
    plan(state, schemaSet(cut), Goal.of([fact("done"), fact("link", c("a"), c("b"))])),
    ["Cut(a, c)"],
    1,
    1,
    4,
  );
});

test("nogood-violated-by-regress-binding: the regress binding violates the nogood (4 nodes)", () => {
  const schemas = schemaSet(
    schema("AchieveDone", {
      params: [v("x")],
      pre: [fact("ready", v("x"))],
      add: [fact("done")],
      del: [fact("tag", v("x"))],
    }),
    schema("Prep", { add: [fact("ready", c("oak3"))] }),
    schema("Other", { pre: [fact("never")], add: [fact("done")] }),
  );
  expectExhausted(
    plan(
      State.fromFacts([gfact("tag", "oak3")]),
      schemas,
      Goal.of([fact("done"), fact("tag", c("oak3"))]),
      FIRST_PASS,
    ),
    4,
  );
});

test("clobber-conservative-prune: the resolve binding violates the nogood (3 nodes)", () => {
  const schemas = schemaSet(
    schema("AchieveDone", {
      params: [v("x")],
      pre: [fact("taggable", v("x"))],
      add: [fact("done")],
      del: [fact("tag", v("x"))],
    }),
  );
  const state = State.fromFacts([gfact("tag", "oak3"), gfact("taggable", "oak3")]);
  const goal = Goal.of([fact("done"), fact("tag", c("oak3"))]);
  expectExhausted(plan(state, schemas, goal, FIRST_PASS), 3);
});

// --- default-rule behavior that only the complete check produces ---

test("two-regressions-deep: the first pass exhausts after 10 nodes under nogoods", () => {
  const schemas = schemaSet(
    schema("GetAxe", { pre: [fact("axeAvailable")], add: [fact("hasAxe")], cost: 2 }),
    schema("ChopLog", {
      params: [v("tree")],
      pre: [fact("mature", v("tree")), fact("hasAxe")],
      add: [fact("log", v("tree")), fact("felled", v("tree"))],
      del: [fact("mature", v("tree"))],
      cost: 4,
    }),
    schema("MakePlank", {
      params: [v("log")],
      pre: [fact("log", v("log"))],
      add: [fact("plank", v("log"))],
    }),
    schema("MakeFirewood", {
      params: [v("plank")],
      pre: [fact("plank", v("plank"))],
      add: [fact("hasFirewood")],
    }),
  );
  const state = State.fromFacts([gfact("axeAvailable"), gfact("mature", "tree0")]);
  const goal = Goal.of([fact("hasFirewood"), fact("felled", c("tree0"))]);
  expectExhausted(plan(state, schemas, goal, FIRST_PASS), 10);
});

test("woodcutter three-condition goal: default options find the cost-13 plan in 15 nodes in all six orders", () => {
  const facts = Array.from({ length: 20 }, (_, i) => gfact("mature", `tree${i}`));
  const state = State.fromFacts([...facts, gfact("axeAvailable")]);
  const conditions = [fact("hasFirewood"), fact("felled", c("tree7")), fact("hasAxe")];
  for (const p of [
    [0, 1, 2],
    [0, 2, 1],
    [1, 0, 2],
    [1, 2, 0],
    [2, 0, 1],
    [2, 1, 0],
  ]) {
    const outcome = plan(state, woodcutterSchemas(), Goal.of(p.map((i) => conditions[i])));
    expectPlan(outcome, undefined, 5, 13, 15);
    if (outcome.kind === "success") assert.equal(outcome.plan.validate(state).kind, "valid");
  }
});
