// The created-node limit and the bounds checked inside an expansion (`created-node-limit`:
// `specs/regressive-planning`, `specs/search-observation`). Every test names the spec scenario it
// covers. The scenario corpus pins the same edge as data; these tests cover what a corpus file
// cannot express: an observer that cancels, a clock that moves, and the events themselves. They
// port `rust/crates/plant-planner/tests/node_limit.rs` with the same worlds and the same numbers.
//
// The central world is `Fill`: no facts, one schema with no parameters and no preconditions that
// adds `done`, `p(a)` and `p(b)`, and the goal `[done, p(?v1), ..., p(?vn)]`. `done` is the
// selected condition (it has one candidate and `p/1` has two). Its one regress walks the `n`
// remaining conditions, each of which can be discharged by `p(a)`, discharged by `p(b)`, or kept,
// so it has `3^n` children, none rejected, and the first child has no open conditions.

import { test } from "node:test";
import assert from "node:assert/strict";
import { resolve } from "node:path";
import { State } from "../../src/fact_store/mod.ts";
import {
  ActionCost,
  Cost,
  Goal,
  OperatorSchema,
  PlannerOptions,
  type PlanningFailure,
  type PlanningOutcome,
  type SearchEvent,
  SchemaSet,
} from "../../src/planner/mod.ts";
import { compareCanonical, type Fact, GroundFact } from "../../src/unification/mod.ts";
import { collectScenarioFiles } from "../corpus/check.ts";
import type { Scenario } from "../corpus/model.ts";
import { loadScenarioFile } from "../corpus/validate.ts";
import { encodeTrace } from "../fixtures/search_trace.ts";
import {
  c,
  fact,
  unwrap,
  v,
  planBackward as plan,
  backwardInit,
  type BackwardInit,
} from "../helpers.ts";

// --- worlds ---------------------------------------------------------------------------------

interface World {
  readonly state: State;
  readonly schemas: SchemaSet;
  readonly goal: Goal;
}

const ground = (functor: string, ...args: string[]): GroundFact =>
  unwrap(GroundFact.create(functor, args.map(c)));

function schema(
  name: string,
  spec: {
    params?: string[];
    pre?: Fact[];
    add?: Fact[];
    del?: Fact[];
    cost?: number;
  },
): OperatorSchema {
  return unwrap(
    OperatorSchema.create({
      name,
      parameters: (spec.params ?? []).map(v),
      preconditions: spec.pre,
      addList: spec.add,
      deleteList: spec.del,
      cost: ActionCost.static(unwrap(Cost.create(spec.cost ?? 1))),
    }),
  );
}

function world(state: State, schemas: OperatorSchema[], goal: Fact[]): World {
  return { state, schemas: unwrap(SchemaSet.create(schemas)), goal: Goal.of(goal) };
}

/** The `Fill` world with `n` conditions `p(?v1)` to `p(?vn)` beside `done`. */
function fillWorld(n: number): World {
  const fill = schema("Fill", {
    add: [fact("done"), fact("p", c("a")), fact("p", c("b"))],
  });
  const conditions = [
    fact("done"),
    ...Array.from({ length: n }, (_, i) => fact("p", v(`v${i + 1}`))),
  ];
  return world(State.empty(), [fill], conditions);
}

/**
 * Two schemas, `Mark(?x)` (adds `marked(?x)`, deletes `ready`) and `Ready` (adds `ready`, deletes
 * `marked(a)`), no facts, goal `[marked(a), ready]`. Whichever condition is selected, its only
 * candidate deletes the other, still-open condition, so every candidate is rejected.
 */
function markReadyWorld(): World {
  const mark = schema("Mark", {
    params: ["x"],
    add: [fact("marked", v("x"))],
    del: [fact("ready")],
  });
  const ready = schema("Ready", { add: [fact("ready")], del: [fact("marked", c("a"))] });
  return world(State.empty(), [mark, ready], [fact("marked", c("a")), fact("ready")]);
}

/**
 * Goal `[g]` with five schemas that each add `g`. Under `maxPlanLength` 0 every one of them is
 * rejected for the plan-length limit.
 */
function fiveRejectionsWorld(): World {
  const schemas = [1, 2, 3, 4, 5].map((index) => schema(`G${index}`, { add: [fact("g")] }));
  return world(State.empty(), schemas, [fact("g")]);
}

/**
 * ADR-0005's world from the corpus scenario `unground-solution-keeps-searching`. `Explore(?to)`
 * at cost 1 reaches a solution first, but `?to` never grounds, so that solution is skipped. Node
 * numbers: the root is 0, `Explore` 1, `VisitKnown` 2, the unground solution 3, and the plan's
 * solution 4.
 */
function ungroundWorld(): World {
  const explore = schema("Explore", {
    params: ["to"],
    pre: [fact("hasMap")],
    add: [fact("visited", v("to"))],
  });
  const visitKnown = schema("VisitKnown", {
    params: ["x"],
    pre: [fact("known", v("x"))],
    add: [fact("visited", v("x"))],
    cost: 5,
  });
  return world(
    State.fromFacts([ground("hasMap"), ground("known", "a")]),
    [explore, visitKnown],
    [fact("visited", v("s"))],
  );
}

/**
 * Goal `[a, b]` with `A` adding `a` and `B` adding `b`. The two conditions are tied for selection,
 * so with `branchOverTiedConditions` both are selected in one expansion.
 */
function tiedWorld(): World {
  const addA = schema("A", { add: [fact("a")] });
  const addB = schema("B", { add: [fact("b")] });
  return world(State.empty(), [addA, addB], [fact("a"), fact("b")]);
}

function planWorld(w: World, init: BackwardInit = {}): PlanningOutcome {
  return plan(w.state, w.schemas, w.goal, unwrap(PlannerOptions.create(backwardInit(init))));
}

// --- observation helpers ----------------------------------------------------------------------

/** Time that moves only when a test moves it. */
function fakeClock(): { now: () => number; advance: (ms: number) => void } {
  let elapsed = 0;
  return {
    now: () => elapsed,
    advance: (ms: number): void => {
      elapsed += ms;
    },
  };
}

/**
 * Records every event, then lets `hook` look at all the events so far, the one just delivered
 * last.
 */
function observed(
  init: BackwardInit,
  hook: (events: readonly SearchEvent[]) => void = () => {},
): { init: BackwardInit; events: SearchEvent[] } {
  const events: SearchEvent[] = [];
  return {
    init: {
      ...init,
      observer: (event: SearchEvent) => {
        events.push(event);
        hook(events);
      },
    },
    events,
  };
}

/** The node of the most recent node-creation event, if the event just delivered is one. */
function createdNode(events: readonly SearchEvent[]): number | undefined {
  const last = events.at(-1);
  return last?.kind === "nodeCreated" ? last.node : undefined;
}

const countKind = (events: readonly SearchEvent[], kind: SearchEvent["kind"]): number =>
  events.filter((event) => event.kind === kind).length;
const countCreated = (events: readonly SearchEvent[]): number => countKind(events, "nodeCreated");
const countRejected = (events: readonly SearchEvent[]): number =>
  countKind(events, "candidateRejected");
const countExpanded = (events: readonly SearchEvent[]): number => countKind(events, "nodeExpanded");

function failureOf(outcome: PlanningOutcome): PlanningFailure {
  if (outcome.kind !== "failure") {
    throw new Error(
      `expected a failure, got the plan ${outcome.plan.steps.map(String).join(", ")}`,
    );
  }
  return outcome;
}

function planOf(outcome: PlanningOutcome): string[] {
  if (outcome.kind !== "success") throw new Error(`expected a plan, got ${outcome.failureKind}`);
  return outcome.plan.steps.map((step) => step.schemaName);
}

/**
 * The limit trips only inside the first expansion of a `Fill` world, so the failure's shape is the
 * same for every limit: one node expanded, `created` nodes created.
 */
function assertLimitReached(failure: PlanningFailure, created: number): void {
  assert.equal(failure.failureKind, "nodeLimitReached");
  assert.equal(failure.diagnostics.nodesCreated, created);
  assert.equal(failure.diagnostics.nodesExpanded, 1);
  assert.equal(failure.ungrounded, undefined);
}

const withLimit = (limit: number | null, init: BackwardInit = {}): BackwardInit => ({
  ...init,
  maxNodesCreated: limit,
});

// --- corpus helpers ---------------------------------------------------------------------------

const dirname: string | undefined = import.meta.dirname;
if (dirname === undefined) throw new Error("import.meta.dirname is unavailable");
const corpusFiles = collectScenarioFiles(resolve(dirname, "../../../corpus"));

function loadScenario(name: string): Scenario {
  const file = corpusFiles.find((f) => f.relative.endsWith(`/${name}.json`));
  assert.ok(file !== undefined, `no corpus scenario named '${name}'`);
  const loaded = loadScenarioFile(file.path);
  assert.ok(loaded.ok, `corpus scenario '${name}' did not load`);
  return loaded.value;
}

/** The scenario's own options, made deterministic: the canonical candidate order, a fixed clock. */
function optionsFor(scenario: Scenario, extra: BackwardInit = {}): BackwardInit {
  return { ...scenario.options, candidateOrdering: compareCanonical, clock: () => 0, ...extra };
}

/**
 * Whether the tests that sweep the corpus leave this scenario out. A scenario that expects
 * `nodeLimitReached` is decided by the limit: it has no outcome to compare once the limit is
 * removed, two of them were written because they exhaust memory without it, and recording every
 * event of the larger ones would cost a test more than it tells. The corpus runner checks those
 * scenarios, and the `Fill` tests here count their events.
 */
function decidedByTheLimit(scenario: Scenario): boolean {
  const expected = scenario.expectation;
  return expected.kind === "failure" && expected.failureKind === "nodeLimitReached";
}

/** Plans a scenario; `undefined` for a `schemaRejection` scenario, which never plans. */
function runScenario(scenario: Scenario, init: BackwardInit): PlanningOutcome | undefined {
  const schemas = SchemaSet.create(scenario.schemas, scenario.limits);
  if (!schemas.ok) return undefined;
  return plan(
    State.fromFacts(scenario.initialFacts),
    schemas.value,
    Goal.of(scenario.goal),
    unwrap(PlannerOptions.create(backwardInit(init))),
  );
}

// --- Requirement: The created-node limit is on by default --------------------------------------

test("node-limit/scenario: default options stop a 531,441-child expansion at 200,000 nodes", () => {
  // `Fill` with twelve conditions: 3^12 = 531,441 children. Planned with no options set.
  const failure = failureOf(planWorld(fillWorld(12)));
  assertLimitReached(failure, 200_000);
});

test("node-limit/the library default is 200,000 and the iteration cap is unchanged", () => {
  assert.equal(PlannerOptions.DEFAULT.maxNodesCreated, 200_000);
  assert.equal(PlannerOptions.DEFAULT.maxIterations, 20_000);
});

test("node-limit/scenario: the host sets another limit, 50", () => {
  assertLimitReached(failureOf(planWorld(fillWorld(5), withLimit(50))), 50);
});

test("node-limit/scenario: the host removes the limit", () => {
  const outcome = planWorld(fillWorld(5), withLimit(null));
  assert.deepEqual(planOf(outcome), ["Fill"]);
  assert.equal(outcome.diagnostics.nodesCreated, 244);
  assert.equal(outcome.diagnostics.nodesExpanded, 2);
});

// --- Requirement: The created-node limit is exact ---------------------------------------------

test("node-limit/scenario: one node short, 243 of 244", () => {
  const { init, events } = observed(withLimit(243));
  const failure = failureOf(planWorld(fillWorld(5), init));

  assertLimitReached(failure, 243);
  // The first child has no open conditions, so a solution node was created, and the call still
  // fails: a stopped search does not look through the open list for a plan.
  assert.deepEqual(failure.diagnostics.closestGoalSet, []);
  // The events count the same 243 nodes.
  assert.equal(countCreated(events), 243);
});

test("node-limit/scenario: exactly enough, 244 of 244", () => {
  const { init, events } = observed(withLimit(244));
  const outcome = planWorld(fillWorld(5), init);

  assert.deepEqual(planOf(outcome), ["Fill"]);
  assert.equal(outcome.diagnostics.nodesCreated, 244);
  assert.equal(outcome.diagnostics.nodesExpanded, 2);
  assert.equal(countCreated(events), 244);
});

test("node-limit/a limit of one creates the root and fails at the first child", () => {
  const { init, events } = observed(withLimit(1));
  assertLimitReached(failureOf(planWorld(fillWorld(5), init)), 1);
  // Root, its expansion, the selection of `done`; nothing follows the stop.
  assert.deepEqual(
    events.map((event) => [event.kind, "node" in event ? event.node : undefined]),
    [
      ["nodeCreated", 0],
      ["nodeExpanded", 0],
      ["conditionSelected", 0],
    ],
  );
});

test("node-limit/scenario: a limit of zero fails before the root with no event", () => {
  const { init, events } = observed(withLimit(0));
  const failure = failureOf(planWorld(fillWorld(5), init));

  assert.equal(failure.failureKind, "nodeLimitReached");
  assert.equal(failure.diagnostics.nodesCreated, 0);
  assert.equal(failure.diagnostics.nodesExpanded, 0);
  assert.deepEqual(events, []);
});

test("node-limit/a limit of zero is reported even when the call is already cancelled", () => {
  // The one place a cancelled call does not report `cancelled` (design decision 1).
  const controller = new AbortController();
  controller.abort();
  const { init, events } = observed(withLimit(0, { signal: controller.signal }));
  const failure = failureOf(planWorld(fillWorld(5), init));

  assert.equal(failure.failureKind, "nodeLimitReached");
  assert.equal(failure.diagnostics.nodesCreated, 0);
  assert.equal(failure.diagnostics.nodesExpanded, 0);
  assert.deepEqual(events, []);

  // Control: with room for the root, the same cancelled call reports the cancellation.
  const control = failureOf(planWorld(fillWorld(5), withLimit(1, { signal: controller.signal })));
  assert.equal(control.failureKind, "cancelled");
});

test("node-limit/a limit of zero does not fail a goal that already holds", () => {
  const holds = world(State.fromFacts([ground("done")]), [], [fact("done")]);
  const outcome = planWorld(holds, withLimit(0));
  assert.equal(outcome.kind, "success");
  assert.deepEqual(planOf(outcome), []);
  assert.equal(outcome.diagnostics.nodesCreated, 0);
});

test("node-limit/scenario: a rejected candidate does not trip the limit", () => {
  // Limit 1: the root is the one node created and every candidate of its expansion is rejected,
  // so the limit is never needed again and the search is exhausted rather than limited. A second
  // pass would need a root of its own.
  const { init, events } = observed(withLimit(1, { maxSelectionRevisits: 0 }));
  const failure = failureOf(planWorld(markReadyWorld(), init));

  assert.equal(failure.failureKind, "searchExhausted");
  assert.equal(failure.diagnostics.nodesCreated, 1);
  assert.equal(failure.diagnostics.nodesExpanded, 1);
  assert.ok(countRejected(events) >= 1, "the world must really reject a candidate");
  assert.equal(countCreated(events), 1);
});

// --- Requirement: Nodes created are counted in every outcome ----------------------------------

test("node-limit/scenario: a plan reports nodes created", () => {
  const scenario = loadScenario("firewood-basic");
  const { init, events } = observed(optionsFor(scenario));
  const outcome = runScenario(scenario, init);
  assert.ok(outcome?.kind === "success", "firewood-basic has a plan");

  const created = outcome.diagnostics.nodesCreated;
  assert.ok(created >= outcome.diagnostics.nodesExpanded);
  assert.equal(created, countCreated(events));
});

test("node-limit/scenario: goal already satisfied reports zero nodes created", () => {
  const scenario = loadScenario("already-satisfied");
  const { init, events } = observed(optionsFor(scenario));
  const outcome = runScenario(scenario, init);
  assert.ok(outcome?.kind === "success", "the goal already holds");

  assert.deepEqual(planOf(outcome), []);
  assert.equal(outcome.diagnostics.nodesCreated, 0);
  assert.equal(outcome.diagnostics.nodesExpanded, 0);
  assert.deepEqual(events, []);
});

test("node-limit/nodes created equals the node-creation events in every outcome of every corpus scenario", () => {
  // Plans, exhaustion, the iteration cap and the unground failure all occur in the corpus.
  let checked = 0;
  const kinds = new Set<string>();
  for (const file of corpusFiles) {
    const loaded = loadScenarioFile(file.path);
    assert.ok(loaded.ok, file.relative);
    // Only the `backward` search reports to an observer.
    if (decidedByTheLimit(loaded.value) || loaded.value.options.strategy !== "backward") continue;
    const { init, events } = observed(optionsFor(loaded.value));
    const outcome = runScenario(loaded.value, init);
    if (outcome === undefined) continue;
    const d = outcome.diagnostics;
    assert.equal(d.nodesCreated, countCreated(events), file.relative);
    assert.ok(d.nodesCreated >= d.nodesExpanded, file.relative);
    kinds.add(outcome.kind === "success" ? "plan" : outcome.failureKind);
    checked++;
  }
  assert.ok(checked > 0);
  assert.ok(kinds.has("plan") && kinds.has("searchExhausted"), [...kinds].join(", "));
});

// --- Requirement: A limit that does not trip changes nothing ----------------------------------

/**
 * Everything about an outcome except elapsed time. Fresh variable numbers are process-wide, so
 * they differ between any two calls and are stripped.
 */
function summary(outcome: PlanningOutcome): unknown {
  const d = outcome.diagnostics;
  return {
    result:
      outcome.kind === "success"
        ? [outcome.plan.steps.map(String), outcome.plan.totalCost.value]
        : [outcome.failureKind, String(outcome.ungrounded)],
    nodesExpanded: d.nodesExpanded,
    nodesCreated: d.nodesCreated,
    closest: d.closestGoalSet.map((f) => String(f).replace(/#\d+/g, "")),
    closestPlanLength: d.closestPartialPlanLength,
    pruned: d.planLengthBoundPruned,
  };
}

test("node-limit/scenario: existing pins hold, every corpus scenario is the same under default, none and exact", () => {
  let compared = 0;
  for (const file of corpusFiles) {
    const loaded = loadScenarioFile(file.path);
    assert.ok(loaded.ok, file.relative);
    const scenario = loaded.value;
    if (decidedByTheLimit(scenario) || scenario.options.strategy !== "backward") continue;
    const base = runScenario(scenario, optionsFor(scenario));
    if (base === undefined) continue;
    const created = base.diagnostics.nodesCreated;
    const removed = runScenario(scenario, optionsFor(scenario, withLimit(null)));
    // A limit equal to the nodes the call creates never trips: `created` pushes fit.
    const exact = runScenario(scenario, optionsFor(scenario, withLimit(created)));
    assert.ok(removed !== undefined && exact !== undefined, file.relative);

    assert.deepEqual(summary(removed), summary(base), `${file.relative}: limit removed`);
    assert.deepEqual(summary(exact), summary(base), `${file.relative}: limit ${created}`);
    compared++;
  }
  assert.ok(compared > 0);
});

test("node-limit/a limit that does not trip changes nothing in the fill world", () => {
  const w = fillWorld(5);
  const base = planWorld(w);
  const removed = planWorld(w, withLimit(null));
  assert.deepEqual(summary(removed), summary(base));
  assert.equal(base.diagnostics.nodesCreated, 244);
});

// --- Requirement: A regress examines its discharge branches one at a time ---------------------

test("node-limit/scenario: a regress far wider than the limit, 13 conditions", () => {
  // 3^13 = 1,594,323 discharge branches, limit 10.
  const { init, events } = observed(withLimit(10));
  assertLimitReached(failureOf(planWorld(fillWorld(13), init)), 10);
  assert.equal(countCreated(events), 10);
});

test("node-limit/a regress of 3^20 branches returns at once under a limit of 10", () => {
  // 3^20 = 3,486,784,401 branches. Only a walk that yields one branch at a time can return here:
  // a walk that builds the list of branches first needs a list of that length before it pushes
  // the first child, and does not finish in any time or memory a test can afford.
  assertLimitReached(failureOf(planWorld(fillWorld(20), withLimit(10))), 10);
});

test("node-limit/scenario: order is unchanged, nine children of a two-condition regress", () => {
  // `Fill` with `[done, p(?v1), p(?v2)]`. The walk visits `p(?v1)` then `p(?v2)` (canonical
  // order: equal functor and arity, then variables by name). For each, in this order: discharged
  // by `p(a)`, discharged by `p(b)`, kept. The first condition is the most significant, so the
  // children are, with node 0 the root:
  //
  //   node  p(?v1)  p(?v2)    open after          supplied (open ones first, in order)
  //   1     a       a         []                  [p(a), p(a)]
  //   2     a       b         []                  [p(a), p(b)]
  //   3     a       kept      [p(?v2)]            [p(a)]
  //   4     b       a         []                  [p(b), p(a)]
  //   5     b       b         []                  [p(b), p(b)]
  //   6     b       kept      [p(?v2)]            [p(b)]
  //   7     kept    a         [p(?v1)]            [p(a)]
  //   8     kept    b         [p(?v1)]            [p(b)]
  //   9     kept    kept      [p(?v1), p(?v2)]    []
  const expected: Array<[number, string[], string[]]> = [
    [1, [], ["p(a)", "p(a)"]],
    [2, [], ["p(a)", "p(b)"]],
    [3, ["p(?v2)"], ["p(a)"]],
    [4, [], ["p(b)", "p(a)"]],
    [5, [], ["p(b)", "p(b)"]],
    [6, ["p(?v2)"], ["p(b)"]],
    [7, ["p(?v1)"], ["p(a)"]],
    [8, ["p(?v1)"], ["p(b)"]],
    [9, ["p(?v1)", "p(?v2)"], []],
  ];

  const { init, events } = observed(withLimit(null));
  const outcome = planWorld(fillWorld(2), init);
  assert.deepEqual(planOf(outcome), ["Fill"]);
  assert.equal(outcome.diagnostics.nodesCreated, 10);

  const children = encodeTrace(events).flatMap((event) => {
    if (event.created === undefined || event.parent === undefined) return [];
    assert.deepEqual([event.parent, event.operator], [0, "Fill"]);
    return [[event.created, event.open, event.supplied]];
  });
  assert.deepEqual(children, expected);
});

// --- Requirement: A stop inside an expansion reports the search so far ------------------------

test("node-limit/scenario: counts at the stop, one expanded and created equal to the limit", () => {
  for (const limit of [1, 2, 50, 243]) {
    assertLimitReached(failureOf(planWorld(fillWorld(5), withLimit(limit))), limit);
  }
});

test("node-limit/scenario: a solution node waiting on the open list is not returned", () => {
  // Child 1 of the single expansion has no open conditions. A limit of 2 creates exactly the root
  // and that child, then trips on the second child. The open list holds a solution node, and the
  // planner still returns the failure.
  const { init, events } = observed(withLimit(2));
  const failure = failureOf(planWorld(fillWorld(5), init));

  assertLimitReached(failure, 2);
  assert.deepEqual(failure.diagnostics.closestGoalSet, []);
  assert.ok(
    events.some(
      (event) => event.kind === "nodeCreated" && event.node === 1 && event.open.length === 0,
    ),
    "node 1 is created with no open condition",
  );
  assert.ok(!events.some((event) => event.kind === "solutionAccepted"));
});

test("node-limit/scenario: an unground solution was skipped earlier and the limit then trips", () => {
  // Worked from the trace in `fixtures/search-trace/unground-solution-keeps-searching.json`:
  // nodes 0 to 3 are created and 3 (the cheap `Explore` solution) is skipped as unground. The
  // fifth node, the real plan, would be the one to create. A limit of 4 stops there.
  const { init, events } = observed(withLimit(4));
  const failure = failureOf(planWorld(ungroundWorld(), init));

  assert.equal(failure.failureKind, "nodeLimitReached");
  assert.equal(failure.ungrounded, undefined);
  assert.equal(failure.diagnostics.nodesCreated, 4);
  assert.ok(
    events.some((event) => event.kind === "solutionSkipped" && event.node === 3),
    "a solution must have been skipped before the failure",
  );
  assert.equal(countCreated(events), 4);

  // The control: one more node and the same search returns the plan.
  const outcome = planWorld(ungroundWorld(), withLimit(5));
  assert.deepEqual(planOf(outcome), ["VisitKnown"]);
  assert.equal(outcome.diagnostics.nodesCreated, 5);
});

// --- Requirement: Bounds are checked inside an expansion --------------------------------------

test("node-limit/scenario: cancelled while children are being created", () => {
  // The root and three children exist when the fourth `nodeCreated` event cancels.
  const controller = new AbortController();
  const { init, events } = observed(withLimit(null, { signal: controller.signal }), (seen) => {
    if (countCreated(seen) === 4) controller.abort();
  });
  const failure = failureOf(planWorld(fillWorld(5), init));

  assert.equal(failure.failureKind, "cancelled");
  assert.equal(failure.diagnostics.nodesCreated, 4);
  assert.equal(failure.diagnostics.nodesExpanded, 1);
  assert.equal(countCreated(events), 4);
  // The cancelling event is the last one delivered.
  assert.equal(createdNode(events), 3);
});

test("node-limit/scenario: timeout passes during an expansion", () => {
  const clock = fakeClock();
  const init: BackwardInit = withLimit(null, { clock: clock.now, timeoutMs: 10 });

  // Nothing else moves this clock, so without the observer the search runs to its plan.
  assert.equal(planWorld(fillWorld(5), init).kind, "success");

  // The second child's creation takes the clock to the timeout, with 241 candidates to go.
  const watched = observed(init, (seen) => {
    if (createdNode(seen) === 2) clock.advance(10);
  });
  const failure = failureOf(planWorld(fillWorld(5), watched.init));

  assert.equal(failure.failureKind, "timeoutReached");
  assert.equal(failure.diagnostics.nodesCreated, 3);
  assert.equal(failure.diagnostics.nodesExpanded, 1);
  assert.ok(failure.diagnostics.elapsedMs >= 10);
  // No candidate is examined after the timeout passes.
  assert.equal(createdNode(watched.events), 2);
});

test("node-limit/scenario: cancelled while candidates are being rejected", () => {
  const w = fiveRejectionsWorld();
  const rejecting = (init: BackwardInit = {}): BackwardInit =>
    withLimit(null, { ...init, maxPlanLength: 0 });

  // The premise: left alone, the expansion rejects all five candidates and the search ends.
  const left = observed(rejecting());
  assert.equal(failureOf(planWorld(w, left.init)).failureKind, "searchExhausted");
  assert.equal(countRejected(left.events), 5);
  assert.ok(
    left.events.every(
      (event) => event.kind !== "candidateRejected" || event.reason.kind === "planLengthLimit",
    ),
  );

  // Cancelled during the first rejection: not exhausted, and no later candidate is examined.
  const controller = new AbortController();
  const cancelled = observed(rejecting({ signal: controller.signal }), (seen) => {
    if (seen.at(-1)?.kind === "candidateRejected") controller.abort();
  });
  const failure = failureOf(planWorld(w, cancelled.init));

  assert.equal(failure.failureKind, "cancelled");
  assert.equal(failure.diagnostics.nodesCreated, 1);
  assert.equal(failure.diagnostics.nodesExpanded, 1);
  assert.equal(countRejected(cancelled.events), 1);
  assert.equal(cancelled.events.at(-1)?.kind, "candidateRejected");
});

/**
 * Facts `p(a)`, `p(b)`, `p(c)`, the schema `Use(?x)` (needs `p(?x)`, adds `done`) and the goal
 * `[done]`. Node 0 is the root, node 1 regresses `Use`, and expanding node 1 resolves `p(?x)`
 * against three facts: nodes 2, 3 and 4.
 */
function resolveWorld(): World {
  const use = schema("Use", { params: ["x"], pre: [fact("p", v("x"))], add: [fact("done")] });
  return world(
    State.fromFacts([ground("p", "a"), ground("p", "b"), ground("p", "c")]),
    [use],
    [fact("done")],
  );
}

test("node-limit/cancelled and timed out while a resolve is creating children, no later fact is examined", () => {
  // Not in the Rust file, whose worlds only regress: the resolve loop has its own checkpoint, and
  // removing it left every other test green.
  const ordered: BackwardInit = { candidateOrdering: compareCanonical };
  const unbounded = observed(withLimit(null, ordered));
  const outcome = planWorld(resolveWorld(), unbounded.init);
  assert.equal(outcome.kind, "success");
  assert.equal(outcome.diagnostics.nodesCreated, 5, "the root, `Use`, and three resolves");

  // Cancelled by the event of the first resolve (node 2): facts `p(b)` and `p(c)` are not tried.
  const controller = new AbortController();
  const cancelled = observed(withLimit(null, { ...ordered, signal: controller.signal }), (seen) => {
    if (createdNode(seen) === 2) controller.abort();
  });
  const failure = failureOf(planWorld(resolveWorld(), cancelled.init));
  assert.equal(failure.failureKind, "cancelled");
  assert.equal(failure.diagnostics.nodesCreated, 3);
  assert.equal(failure.diagnostics.nodesExpanded, 2);
  assert.equal(createdNode(cancelled.events), 2);

  const clock = fakeClock();
  const timeout = withLimit(null, { ...ordered, clock: clock.now, timeoutMs: 10 });
  const timed = observed(timeout, (seen) => {
    if (createdNode(seen) === 2) clock.advance(10);
  });
  const late = failureOf(planWorld(resolveWorld(), timed.init));
  assert.equal(late.failureKind, "timeoutReached");
  assert.equal(late.diagnostics.nodesCreated, 3);
  assert.equal(createdNode(timed.events), 2);
});

test("node-limit/scenario: both have tripped at the same check reports cancelled", () => {
  const clock = fakeClock();
  const controller = new AbortController();
  const { init, events } = observed(
    withLimit(null, { clock: clock.now, timeoutMs: 10, signal: controller.signal }),
    (seen) => {
      if (createdNode(seen) === 2) {
        clock.advance(10);
        controller.abort();
      }
    },
  );
  const failure = failureOf(planWorld(fillWorld(5), init));

  assert.equal(failure.failureKind, "cancelled");
  assert.equal(failure.diagnostics.nodesCreated, 3);
  assert.equal(createdNode(events), 2);
});

test("node-limit/a tripped bound wins over a limit that the next push would have reached", () => {
  // Limit 3 would trip at the push of the third node; the signal set by the second node's event is
  // checked first, at the candidate checkpoint, so the call reports `cancelled`.
  const controller = new AbortController();
  const { init } = observed(withLimit(3, { signal: controller.signal }), (seen) => {
    if (createdNode(seen) === 2) controller.abort();
  });
  const failure = failureOf(planWorld(fillWorld(5), init));
  assert.equal(failure.failureKind, "cancelled");
  assert.equal(failure.diagnostics.nodesCreated, 3);
});

// --- Requirement: A bound tripped inside an expansion ends the events -------------------------

test("node-limit/scenario: cancelled from inside an event that is not the last of its expansion", () => {
  // Node 1's event is followed, in the unbounded search, by node 2's.
  const controller = new AbortController();
  const { init, events } = observed(withLimit(null, { signal: controller.signal }), (seen) => {
    if (createdNode(seen) === 1) controller.abort();
  });
  const failure = failureOf(planWorld(fillWorld(5), init));

  assert.equal(failure.failureKind, "cancelled");
  assert.equal(createdNode(events), 1);
});

test("node-limit/scenario: cancelled before the selection of a second tied condition", () => {
  const w = tiedWorld();
  const branching = (init: BackwardInit = {}): BackwardInit =>
    withLimit(null, { ...init, branchOverTiedConditions: true });

  // The premise: the two conditions are tied, and the unbounded events run
  // selection, creation, selection, creation.
  const left = observed(branching());
  assert.equal(planWorld(w, left.init).kind, "success");
  const selections = left.events.flatMap((event, index) =>
    event.kind === "conditionSelected" && event.node === 0 ? [index] : [],
  );
  assert.equal(selections.length, 2, "two tied conditions are selected");
  const afterFirst = left.events[selections[0] + 1];
  assert.ok(afterFirst.kind === "nodeCreated" && afterFirst.node === 1);
  assert.equal(selections[1], selections[0] + 2);

  // Cancelled during the first condition's last event: the second selection is not delivered.
  const controller = new AbortController();
  const cancelled = observed(branching({ signal: controller.signal }), (seen) => {
    if (createdNode(seen) === 1) controller.abort();
  });
  const failure = failureOf(planWorld(w, cancelled.init));

  assert.equal(failure.failureKind, "cancelled");
  assert.equal(failure.diagnostics.nodesCreated, 2);
  assert.equal(failure.diagnostics.nodesExpanded, 1);
  assert.equal(createdNode(cancelled.events), 1);
  assert.equal(
    countKind(cancelled.events, "conditionSelected"),
    1,
    "the second tied condition is never selected",
  );
});

test("node-limit/scenario: created-node limit ends the events, firewood-basic limit 4", () => {
  // The events are the first twelve of the unbounded `firewood-basic` trace, ending with the
  // selection of `axeAvailable` at node 3, which is the fifth node's condition.
  const scenario = loadScenario("firewood-basic");
  const unbounded = observed(optionsFor(scenario));
  assert.equal(runScenario(scenario, unbounded.init)?.kind, "success");
  const full = encodeTrace(unbounded.events);

  const limited = observed(optionsFor(scenario, withLimit(4)));
  const failure = failureOf(runScenario(scenario, limited.init) ?? fail("schemas rejected"));
  const seen = encodeTrace(limited.events);

  assert.equal(failure.failureKind, "nodeLimitReached");
  assert.equal(failure.diagnostics.nodesCreated, 4);
  assert.deepEqual(seen, full.slice(0, seen.length));
  assert.equal(seen.length, 12);
  const last = limited.events.at(-1);
  assert.ok(
    last?.kind === "conditionSelected" &&
      last.node === 3 &&
      last.condition.functor === "axeAvailable",
    JSON.stringify(seen.at(-1)),
  );
});

function fail(message: string): never {
  throw new Error(message);
}

test("node-limit/a stopped call delivers exactly the first events of the unbounded search", () => {
  // `Fill` with three conditions: 27 children. Every limit below that stops inside the one
  // expansion, and the events are a prefix of the unbounded search's, ending in a creation.
  const unbounded = observed(withLimit(null));
  assert.equal(planWorld(fillWorld(3), unbounded.init).kind, "success");
  const full = encodeTrace(unbounded.events);

  for (const limit of [1, 2, 5, 10, 27]) {
    const { init, events } = observed(withLimit(limit));
    const failure = failureOf(planWorld(fillWorld(3), init));
    const seen = encodeTrace(events);

    assertLimitReached(failure, limit);
    assert.equal(countCreated(events), limit, `limit ${limit}`);
    assert.deepEqual(seen, full.slice(0, seen.length), `limit ${limit}`);
    // Root, expansion, selection, then one event for each child; no event follows the stop.
    assert.equal(events.length, 3 + (limit - 1), `limit ${limit}`);
    assert.equal(countExpanded(events), 1, `limit ${limit}`);
  }
});

test("node-limit/a stopped search is deterministic", () => {
  const runOnce = (): unknown => {
    const { init, events } = observed(withLimit(100));
    const failure = failureOf(planWorld(fillWorld(5), init));
    return [
      failure.diagnostics.nodesCreated,
      failure.diagnostics.nodesExpanded,
      encodeTrace(events),
    ];
  };
  assert.deepEqual(runOnce(), runOnce());
});

// --- the error rail ---------------------------------------------------------------------------

test("node-limit/the limit is reported as a failure value, never thrown", () => {
  for (const limit of [0, 1, 2, 10]) {
    assert.doesNotThrow(() => planWorld(fillWorld(13), withLimit(limit)), `limit ${limit}`);
    assert.doesNotThrow(() => planWorld(markReadyWorld(), withLimit(limit)), `limit ${limit}`);
  }
});

// --- the diagnostics value ------------------------------------------------------------------

test("node-limit/the diagnostics of a limit failure are frozen and carry the count", () => {
  const failure = failureOf(planWorld(fillWorld(5), withLimit(7)));
  assert.ok(Object.isFrozen(failure.diagnostics));
  assert.throws(() => {
    (failure.diagnostics as { nodesCreated: number }).nodesCreated = 0;
  }, TypeError);
  assert.equal(failure.diagnostics.nodesCreated, 7);
});
