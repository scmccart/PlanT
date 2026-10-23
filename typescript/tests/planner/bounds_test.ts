import assert from "node:assert/strict";
import { State } from "../../src/fact_store/state.ts";
import { Cost } from "../../src/planner/cost.ts";
import { Goal } from "../../src/planner/goal.ts";
import { PlannerOptions } from "../../src/planner/options.ts";
import { plan, type PlanningFailure, type PlanningOutcome } from "../../src/planner/planner.ts";
import { ActionCost, OperatorSchema } from "../../src/planner/schema.ts";
import { SchemaSet } from "../../src/planner/schema_set.ts";
import { Fact, GroundFact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import { Constant, type Term, Variable } from "../../src/unification/term.ts";

function unwrap<T, E extends { toString(): string }>(r: Result<T, E>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error}`);
  return r.value;
}
const c = (s: string) => unwrap(Constant.string(s));
const v = (name: string) => unwrap(Variable.create(name));
const fact = (functor: string, ...args: Term[]) => unwrap(Fact.create(functor, args));
const gfact = (functor: string, ...args: string[]) =>
  unwrap(GroundFact.create(functor, args.map(c)));
const schema = (
  name: string,
  spec: { params?: Variable[]; pre?: Fact[]; add?: Fact[]; del?: Fact[]; cost?: number },
) =>
  unwrap(OperatorSchema.create({
    name,
    parameters: spec.params,
    preconditions: spec.pre,
    addList: spec.add,
    deleteList: spec.del,
    cost: ActionCost.static(unwrap(Cost.create(spec.cost ?? 1))),
  }));
const options = (init: Parameters<typeof PlannerOptions.create>[0]) =>
  unwrap(PlannerOptions.create(init));

const firewoodSchemas = () =>
  unwrap(SchemaSet.create([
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
      del: [fact("log", v("log"))],
    }),
  ]));
const firewoodState = () =>
  State.fromFacts([gfact("mature", "oak3"), gfact("mature", "birch7"), gfact("axeAvailable")]);
const goal = () => Goal.of([fact("hasFirewood")]);

/** A clock advancing one millisecond per call, recording how often it was read. */
function steppingClock() {
  const clock = { calls: 0, now: () => clock.calls++ };
  return clock;
}
function failure(outcome: PlanningOutcome): PlanningFailure {
  if (outcome.kind !== "failure") throw new Error("expected a failure");
  return outcome;
}

// --- timeout ---

Deno.test("timeoutReached is driven by a test clock with no sleeping", () => {
  const clock = steppingClock();
  const f = failure(
    plan(
      State.empty(),
      firewoodSchemas(),
      goal(),
      options({ timeoutMs: 1, clock: clock.now }),
    ),
  );
  assert.equal(f.failureKind, "timeoutReached");
});

Deno.test("timeout trips after exactly the predicted number of expansions", () => {
  // One read establishes `start`; each iteration's timeout check reads one more, so iteration k
  // sees k ms and a 3 ms budget trips at k = 3, after exactly 2 expansions.
  const clock = steppingClock();
  const f = failure(
    plan(
      firewoodState(),
      firewoodSchemas(),
      goal(),
      options({ maxIterations: null, timeoutMs: 3, clock: clock.now }),
    ),
  );
  assert.equal(f.failureKind, "timeoutReached");
  assert.equal(f.diagnostics.nodesExpanded, 2);
});

Deno.test("the clock is read only at start and for diagnostics when no timeout is set", () => {
  const clock = steppingClock();
  const outcome = plan(firewoodState(), firewoodSchemas(), goal(), options({ clock: clock.now }));
  assert.equal(outcome.kind, "success");
  assert.equal(clock.calls, 2);
  assert.equal(outcome.diagnostics.elapsedMs, 1);

  const failClock = steppingClock();
  const f = failure(
    plan(
      State.empty(),
      firewoodSchemas(),
      goal(),
      options({ maxIterations: 1, clock: failClock.now }),
    ),
  );
  assert.equal(failClock.calls, 2);
  assert.equal(f.diagnostics.elapsedMs, 1);
});

Deno.test("a zero timeout trips before any expansion", () => {
  const clock = steppingClock();
  const f = failure(
    plan(firewoodState(), firewoodSchemas(), goal(), options({ timeoutMs: 0, clock: clock.now })),
  );
  assert.equal(f.failureKind, "timeoutReached");
  assert.equal(f.diagnostics.nodesExpanded, 0);
});

// --- cancellation ---

Deno.test("a pre-aborted signal reports cancelled with zero expansions", () => {
  const controller = new AbortController();
  controller.abort();
  const f = failure(
    plan(State.empty(), firewoodSchemas(), goal(), options({ signal: controller.signal })),
  );
  assert.equal(f.failureKind, "cancelled");
  assert.equal(f.diagnostics.nodesExpanded, 0);
  assert.equal(f.ungrounded, undefined);
});

Deno.test("cancellation outranks the iteration bound at the same checkpoint", () => {
  const controller = new AbortController();
  controller.abort();
  const f = failure(
    plan(
      State.empty(),
      firewoodSchemas(),
      goal(),
      options({ maxIterations: 0, timeoutMs: 0, signal: controller.signal }),
    ),
  );
  assert.equal(f.failureKind, "cancelled");
});

Deno.test("the iteration bound outranks the timeout at the same checkpoint", () => {
  const f = failure(
    plan(
      State.empty(),
      firewoodSchemas(),
      goal(),
      options({ maxIterations: 0, timeoutMs: 0, clock: steppingClock().now }),
    ),
  );
  assert.equal(f.failureKind, "iterationLimitReached");
});

Deno.test("an abort during the search is observed at the next checkpoint; the reason is never read", () => {
  const controller = new AbortController();
  controller.abort();
  const signal = new AbortController().signal;
  Object.defineProperty(signal, "reason", {
    get() {
      throw new Error("reason must never be read");
    },
  });
  let polls = 0;
  Object.defineProperty(signal, "aborted", { get: () => ++polls > 3 });
  const f = failure(plan(State.empty(), firewoodSchemas(), goal(), options({ signal })));
  assert.equal(f.failureKind, "cancelled");
  assert.equal(f.diagnostics.nodesExpanded, 3);
});

// --- maxPlanLength ---

Deno.test("maxPlanLength prunes branches and sets the diagnostic flag", () => {
  const f = failure(
    plan(firewoodState(), firewoodSchemas(), goal(), options({ maxPlanLength: 1 })),
  );
  assert.equal(f.failureKind, "searchExhausted");
  assert.equal(f.diagnostics.planLengthBoundPruned, true);
});

Deno.test("a plan of exactly maxPlanLength is legal", () => {
  const outcome = plan(firewoodState(), firewoodSchemas(), goal(), options({ maxPlanLength: 3 }));
  assert.equal(outcome.kind, "success");
  if (outcome.kind === "success") assert.equal(outcome.plan.steps.length, 3);
});

Deno.test("maxPlanLength 0 prunes every regress", () => {
  const f = failure(
    plan(firewoodState(), firewoodSchemas(), goal(), options({ maxPlanLength: 0 })),
  );
  assert.equal(f.failureKind, "searchExhausted");
  assert.equal(f.diagnostics.planLengthBoundPruned, true);
});

Deno.test("the flag stays false when no cap is in play", () => {
  const f = failure(
    plan(firewoodState(), firewoodSchemas(), Goal.of([fact("hasCabin")]), options({})),
  );
  assert.equal(f.diagnostics.planLengthBoundPruned, false);
});

Deno.test("the fuzz-boundary domain finds S0(b), S3, S2 within maxPlanLength 6", () => {
  // S0's unconstrained parameter lets the search spawn fresh instances without end, so the cap
  // is what keeps this domain bounded (corpus/Domains/selection-loses-order-independent-plan).
  const schemas = unwrap(SchemaSet.create([
    schema("S0", {
      params: [v("x0")],
      add: [fact("r", v("x0")), fact("r"), fact("t", v("x0"))],
    }),
    schema("S1", {
      params: [v("x0")],
      pre: [fact("r", v("x0"))],
      add: [fact("p", v("x0")), fact("q", c("a"))],
    }),
    schema("S2", {
      pre: [fact("t", c("b")), fact("q", c("b"))],
      add: [fact("r"), fact("r", c("a"))],
      del: [fact("t")],
    }),
    schema("S3", { add: [fact("p"), fact("q", c("b"))], del: [fact("t", c("c"))] }),
    schema("S4", { pre: [fact("t", c("a"))], add: [fact("p"), fact("t", c("a"))] }),
  ]));
  const state = State.fromFacts([gfact("q")]);
  const g = Goal.of([fact("r"), fact("q"), fact("t", v("g0"))]);
  const outcome = plan(state, schemas, g, options({ maxPlanLength: 6 }));
  assert.equal(outcome.kind, "success");
  if (outcome.kind !== "success") return;
  assert.deepEqual(outcome.plan.steps.map((s) => s.schemaName), ["S0", "S3", "S2"]);
  assert.deepEqual(outcome.plan.steps[0].arguments, [c("b")]);
  assert.equal(outcome.plan.totalCost.value, 3);
  assert.equal(outcome.diagnostics.nodesExpanded, 11);
});

// --- diagnostics ---

Deno.test("closestGoalSet tracks the best node (lower h, ties by lower f) in canonical order", () => {
  // Reaching `{mature, axeAvailable}` drops h to 0 for the first time, so it is the best node.
  const f = failure(
    plan(firewoodState(), firewoodSchemas(), goal(), options({ maxIterations: 4 })),
  );
  assert.equal(f.failureKind, "iterationLimitReached");
  const set = f.diagnostics.closestGoalSet;
  assert.equal(set.length, 2);
  assert.equal(set[0].toString(), "axeAvailable");
  assert.equal(set[1].functor, "mature");
  assert.equal(f.diagnostics.closestPartialPlanLength, 3);
});

Deno.test("a bound tripped immediately reports the goal in canonical order for both permutations", () => {
  const conditions = [fact("hasFirewood"), fact("felled", c("tree7"))];
  const sets = [conditions, [...conditions].reverse()].map((order) =>
    failure(
      plan(State.empty(), firewoodSchemas(), Goal.of(order), options({ maxIterations: 0 })),
    ).diagnostics.closestGoalSet.map(String)
  );
  assert.deepEqual(sets[0], sets[1]);
  assert.deepEqual(sets[0], ["felled(tree7)", "hasFirewood"]);
});

Deno.test("each failure kind carries diagnostics", () => {
  const controller = new AbortController();
  controller.abort();
  const results: [string, PlanningFailure][] = [
    ["searchExhausted", failure(plan(State.empty(), unwrap(SchemaSet.create([])), goal()))],
    [
      "iterationLimitReached",
      failure(plan(State.empty(), firewoodSchemas(), goal(), options({ maxIterations: 1 }))),
    ],
    [
      "timeoutReached",
      failure(
        plan(
          State.empty(),
          firewoodSchemas(),
          goal(),
          options({ timeoutMs: 0, clock: steppingClock().now }),
        ),
      ),
    ],
    [
      "cancelled",
      failure(
        plan(State.empty(), firewoodSchemas(), goal(), options({ signal: controller.signal })),
      ),
    ],
  ];
  for (const [kind, f] of results) {
    assert.equal(f.failureKind, kind);
    assert.ok(f.diagnostics.closestGoalSet.length > 0, kind);
    assert.ok(Number.isFinite(f.diagnostics.elapsedMs), kind);
  }
});

// --- elapsed saturation ---

Deno.test("elapsedMs saturates at zero for a decreasing or NaN clock", () => {
  let tick = 100;
  const decreasing = failure(
    plan(
      State.empty(),
      firewoodSchemas(),
      goal(),
      options({ maxIterations: 1, clock: () => tick-- }),
    ),
  );
  assert.equal(decreasing.diagnostics.elapsedMs, 0);

  const nan = failure(
    plan(State.empty(), firewoodSchemas(), goal(), options({ maxIterations: 1, clock: () => NaN })),
  );
  assert.equal(nan.diagnostics.elapsedMs, 0);

  const success = plan(
    firewoodState(),
    firewoodSchemas(),
    goal(),
    options({ clock: () => tick-- }),
  );
  assert.equal(success.diagnostics.elapsedMs, 0);
});

Deno.test("a NaN clock reads as zero elapsed against the timeout", () => {
  const outcome = plan(
    firewoodState(),
    firewoodSchemas(),
    goal(),
    options({ timeoutMs: 0, clock: () => NaN }),
  );
  assert.equal(failure(outcome).failureKind, "timeoutReached"); // saturated 0 >= 0
});

// --- the sticky planLengthBoundPruned flag ---

// Quick adds `g` outright (cost 5); Slow1 needs m1 (cost 1) and Make1 supplies it. Under a cap of 1
// the cheaper-looking Slow1 chain is cut at its second step, then Quick is found.
const capDomain = () =>
  unwrap(SchemaSet.create([
    schema("Quick", { add: [fact("g")], cost: 5 }),
    schema("Slow1", { pre: [fact("m1")], add: [fact("g")] }),
    schema("Make1", { add: [fact("m1")] }),
  ]));

Deno.test("the flag stays true on a success after an earlier cap prune", () => {
  const outcome = plan(
    State.empty(),
    capDomain(),
    Goal.of([fact("g")]),
    options({ maxPlanLength: 1 }),
  );
  assert.equal(outcome.kind, "success");
  if (outcome.kind !== "success") return;
  assert.deepEqual(outcome.plan.steps.map(String), ["Quick"]);
  assert.equal(outcome.diagnostics.planLengthBoundPruned, true);
});

Deno.test("the flag stays true on iterationLimitReached after a cap prune", () => {
  const f = failure(
    plan(
      State.empty(),
      capDomain(),
      Goal.of([fact("g")]),
      options({ maxPlanLength: 1, maxIterations: 2 }),
    ),
  );
  assert.equal(f.failureKind, "iterationLimitReached");
  assert.equal(f.diagnostics.planLengthBoundPruned, true);
});

Deno.test("the flag stays true on ungroundPlanStep after a cap prune", () => {
  const schemas = unwrap(SchemaSet.create([
    schema("Explore", {
      params: [v("to")],
      pre: [fact("hasMap")],
      add: [fact("visited", v("to"))],
    }),
    schema("Other", {
      params: [v("y")],
      pre: [fact("d1", v("y"))],
      add: [fact("visited", v("y"))],
    }),
    schema("Mk", { add: [fact("d1", c("a"))] }),
  ]));
  const f = failure(
    plan(
      State.fromFacts([gfact("hasMap")]),
      schemas,
      Goal.of([fact("visited", v("s"))]),
      options({ maxPlanLength: 1 }),
    ),
  );
  assert.equal(f.failureKind, "ungroundPlanStep");
  assert.equal(f.diagnostics.planLengthBoundPruned, true);
});

Deno.test("a branch rejected by a nogood does not set the flag", () => {
  // corpus/Soundness/nogood-violated-by-regress-binding: the Prep regress is violated by its
  // binding, so it is rejected before the plan-length check ever sees it.
  const schemas = unwrap(SchemaSet.create([
    schema("AchieveDone", {
      params: [v("x")],
      pre: [fact("ready", v("x"))],
      add: [fact("done")],
      del: [fact("tag", v("x"))],
    }),
    schema("Prep", { add: [fact("ready", c("oak3"))] }),
    schema("Other", { pre: [fact("never")], add: [fact("done")] }),
  ]));
  const state = State.fromFacts([gfact("tag", "oak3")]);
  const g = Goal.of([fact("done"), fact("tag", c("oak3"))]);
  const capped = failure(plan(state, schemas, g, options({ maxPlanLength: 1 })));
  assert.equal(capped.failureKind, "searchExhausted");
  assert.equal(capped.diagnostics.planLengthBoundPruned, false);
  // Control: a cap of 0 does cut valid branches, so the flag mechanism is live in this domain.
  const zero = failure(plan(state, schemas, g, options({ maxPlanLength: 0 })));
  assert.equal(zero.diagnostics.planLengthBoundPruned, true);
});

// --- best-node tie-break ---

function tieBreakDomain(costA: number, costB: number) {
  const schemas = unwrap(SchemaSet.create([
    schema("A", { pre: [fact("q1")], add: [fact("p")], cost: costA }),
    schema("B", { pre: [fact("q2")], add: [fact("p")], cost: costB }),
  ]));
  // The root (containing p) reads 2; both children read 1, so h ties between them.
  const heuristic = (open: ReadonlyArray<Fact>) => open.some((f) => f.functor === "p") ? 2 : 1;
  const f = failure(
    plan(State.empty(), schemas, Goal.of([fact("p")]), options({ maxIterations: 1, heuristic })),
  );
  return f.diagnostics.closestGoalSet.map(String);
}

Deno.test("when h ties, the node with lower f becomes the closest", () => {
  assert.deepEqual(tieBreakDomain(4, 1), ["q2"]); // B pushed second but f=2 beats A's f=5
  assert.deepEqual(tieBreakDomain(1, 4), ["q1"]); // A pushed first and keeps it: f ties are not replaced
});
