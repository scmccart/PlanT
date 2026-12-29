// Revisiting condition selection (`docs/designs/planner.md`, "Preferred Conditions and
// Alternatives"; ADR-0020). The scenario corpus pins the plans and the node counts; these tests
// cover the passes themselves, which only the observer shows.

import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/mod.ts";
import {
  Goal,
  PlannerOptions,
  type PlanningOutcome,
  type SearchEvent,
  SchemaSet,
} from "../../src/planner/mod.ts";
import { loadScenarioStr } from "../corpus/validate.ts";
import { unwrap, planBackward as plan, backwardInit } from "../helpers.ts";

type Limit = number | null;

/** `item` has one candidate and `key` two, so the first pass makes `Use` the step before `Op2`, */
/** and `Use` deletes the `key` that `Op2` needs. */
const CONSUME_AND_RESTORE = `
  "facts": ["key"],
  "schemas": [
    { "name": "Use", "preconditions": ["key"], "add": ["item"], "delete": ["key"] },
    { "name": "Return", "add": ["key"] },
    { "name": "Op2", "preconditions": ["item", "key"], "add": ["done"] }
  ],
  "goal": ["done"]`;

const walking = (goal: string): string => `
  "facts": ["at(yard)", "path(yard, shop)", "path(shop, home)"],
  "schemas": [
    { "name": "Walk", "parameters": ["?x", "?y"], "preconditions": ["at(?x)", "path(?x, ?y)"],
      "add": ["at(?y)"], "delete": ["at(?x)"] },
    { "name": "PickUp", "preconditions": ["at(shop)"], "add": ["has(item)"] }
  ],
  "goal": ${goal}`;

/** The first pass never ends: it extends a chain of `Walk`s. */
const FETCH_AND_RETURN = walking(`["has(item)", "at(home)"]`);

/** As `FETCH_AND_RETURN`, with a goal no path leads to. No pass ends. */
const NO_WAY_THERE = walking(`["has(item)", "at(moon)"]`);

/** `Both` adds both goal conditions and can never run. */
const ONE_OPERATOR_FOR_BOTH = `
  "facts": [],
  "schemas": [ { "name": "Both", "preconditions": ["never"], "add": ["p", "q"] } ],
  "goal": ["p", "q"]`;

interface Observed {
  readonly events: SearchEvent[];
  readonly outcome: PlanningOutcome;
}

function observe(
  body: string,
  maxIterations: Limit,
  maxSelectionRevisits: Limit,
  maxNodesCreated?: number,
): Observed {
  const loaded = loadScenarioStr(
    "world.json",
    "world",
    `{ "name": "world", "description": "d", ${body}, "options": { "strategy": "backward" },
      "expect": { "kind": "plan", "length": 1 } }`,
  );
  if (!loaded.ok) throw new Error(loaded.error.detail);
  const world = loaded.value;
  const events: SearchEvent[] = [];
  const options = unwrap(
    PlannerOptions.create(
      backwardInit({
        maxIterations,
        maxSelectionRevisits,
        maxNodesCreated,
        observer: (event: SearchEvent) => events.push(event),
      }),
    ),
  );
  const outcome = plan(
    State.fromFacts(world.initialFacts),
    unwrap(SchemaSet.create(world.schemas, world.limits)),
    Goal.of(world.goal),
    options,
  );
  return { events, outcome };
}

type Kind = SearchEvent["kind"];
type EventOf<K extends Kind> = Extract<SearchEvent, { kind: K }>;

function ofKind<K extends Kind>(events: ReadonlyArray<SearchEvent>, kind: K): Array<EventOf<K>> {
  return events.filter((event): event is EventOf<K> => event.kind === kind);
}

/** Each announced pass: its revisit limit and its iterations. */
function passes(events: ReadonlyArray<SearchEvent>): Array<[Limit, Limit]> {
  return ofKind(events, "passStarted").map((event) => [
    event.maxRevisits ?? null,
    event.iterations ?? null,
  ]);
}

function passStart(events: ReadonlyArray<SearchEvent>): number {
  const index = events.findIndex((event) => event.kind === "passStarted");
  assert.ok(index >= 0, "a second pass");
  return index;
}

function steps(outcome: PlanningOutcome): string[] {
  if (outcome.kind !== "success") throw new Error(`expected a plan, got ${outcome}`);
  return outcome.plan.steps.map((step) => step.toString());
}

function failure(outcome: PlanningOutcome): [string, number] {
  if (outcome.kind !== "failure") throw new Error("expected a failure");
  return [outcome.failureKind, outcome.diagnostics.nodesExpanded];
}

test("revisits/at zero, consume and restore exhausts after two nodes", () => {
  const { events, outcome } = observe(CONSUME_AND_RESTORE, 20_000, 0);
  assert.deepEqual(failure(outcome), ["searchExhausted", 2]);
  assert.deepEqual(passes(events), []);
});

test("revisits/one revisit or no limit finds the consume and restore plan", () => {
  for (const limit of [1, 2, 7, null]) {
    const { outcome } = observe(CONSUME_AND_RESTORE, 20_000, limit);
    assert.deepEqual(steps(outcome), ["Use", "Return", "Op2"], `${limit}`);
  }
});

test("revisits/a later pass is announced before its root and counts go on", () => {
  const { events, outcome } = observe(CONSUME_AND_RESTORE, 20_000, null);
  assert.deepEqual(passes(events), [[1, 5_000]]);

  const started = passStart(events);
  const createdBefore = ofKind(events.slice(0, started), "nodeCreated").length;
  const root = events[started + 1];
  if (root?.kind !== "nodeCreated") throw new Error("not a root");
  assert.equal(root.parent, undefined);
  assert.equal(root.move, undefined);
  assert.equal(root.node, createdBefore);
  assert.equal(String(root.open[0]), "done");

  assert.equal(outcome.diagnostics.nodesExpanded, ofKind(events, "nodeExpanded").length);
});

test("revisits/alternatives are marked and follow the preferred condition", () => {
  const { events } = observe(CONSUME_AND_RESTORE, 20_000, null);
  const started = passStart(events);
  const first = ofKind(events.slice(0, started), "conditionSelected");
  assert.ok(first.every((selected) => !selected.alternative));

  const later = ofKind(events.slice(started), "conditionSelected");
  const key = later.findIndex(
    (selected) => String(selected.condition) === "key" && selected.alternative,
  );
  assert.ok(key > 0, "`key` is an alternative");
  const before = later[key - 1];
  assert.deepEqual(
    [before.node, String(before.condition), before.alternative],
    [later[key].node, "item", false],
  );
});

test("revisits/a first pass that never ends gives way at its share", () => {
  const { events, outcome } = observe(FETCH_AND_RETURN, 20_000, null);
  assert.deepEqual(steps(outcome), ["Walk(yard, shop)", "PickUp", "Walk(shop, home)"]);
  assert.deepEqual(passes(events), [[1, 5_000]]);
  const expanded = outcome.diagnostics.nodesExpanded;
  assert.ok(expanded > 5_000 && expanded < 5_100, `${expanded}`);
});

test("revisits/a call with no iteration cap still leaves its first pass", () => {
  const { events, outcome } = observe(FETCH_AND_RETURN, null, null);
  assert.equal(steps(outcome).length, 3);
  assert.deepEqual(passes(events), [[1, 5_000]]);
});

test("revisits/a small cap goes to the first pass", () => {
  const { events, outcome } = observe(FETCH_AND_RETURN, 1_000, null);
  assert.deepEqual(failure(outcome), ["iterationLimitReached", 1_000]);
  assert.deepEqual(passes(events), []);

  assert.equal(steps(observe(FETCH_AND_RETURN, 1_100, null).outcome).length, 3);
});

test("revisits/the passes share the iteration cap", () => {
  const run = (cap: number, limit: Limit): Array<[Limit, Limit]> => {
    const { events, outcome } = observe(NO_WAY_THERE, cap, limit);
    assert.deepEqual(failure(outcome), ["iterationLimitReached", cap]);
    return passes(events);
  };
  assert.deepEqual(run(4_003, null), [
    [1, 1_000],
    [2, 1_000],
    [null, 1_003],
  ]);
  // The first pass's minimum leaves the third pass less than its share, and the last nothing.
  assert.deepEqual(run(1_500, null), [
    [1, 375],
    [2, 125],
  ]);
  // The pass at the option's value is the last, and takes what is left.
  assert.deepEqual(run(4_000, 1), [[1, 3_000]]);
  assert.deepEqual(run(4_000, 0), []);
});

test("revisits/the created-node limit spans the passes", () => {
  const created = observe(CONSUME_AND_RESTORE, 20_000, null).outcome.diagnostics.nodesCreated;
  const limited = (limit: number): Observed => observe(CONSUME_AND_RESTORE, 20_000, null, limit);
  assert.equal(steps(limited(created).outcome).length, 3);
  assert.equal(failure(limited(created - 1).outcome)[0], "nodeLimitReached");

  // Two nodes are created in the first pass, which leaves no room for the second pass's root:
  // the pass is not announced.
  const { events, outcome } = limited(2);
  assert.deepEqual(failure(outcome), ["nodeLimitReached", 2]);
  assert.deepEqual(passes(events), []);
});

test("revisits/a pass that withheld nothing is the last", () => {
  // One condition at every node, so there is never an alternative.
  const { events, outcome } = observe(
    `"facts": [],
     "schemas": [ { "name": "Make", "preconditions": ["never"], "add": ["p"] } ],
     "goal": ["p"]`,
    20_000,
    null,
  );
  assert.deepEqual(failure(outcome), ["searchExhausted", 2]);
  assert.deepEqual(passes(events), []);
});

test("revisits/an alternative does not discharge what was regressed before it", () => {
  const { events, outcome } = observe(ONE_OPERATOR_FOR_BOTH, 20_000, null);
  assert.equal(failure(outcome)[0], "searchExhausted");
  // The second pass's root: `Both` for `p` with `q` discharged and kept, then `Both` for `q` with
  // `p` kept only.
  const root = events[passStart(events) + 1];
  if (root?.kind !== "nodeCreated") throw new Error("no root");
  const children = ofKind(events, "nodeCreated").flatMap((event) =>
    event.parent === root.node && event.move?.kind === "regressed"
      ? [[String(event.move.condition), event.move.supplied.length]]
      : [],
  );
  assert.deepEqual(children, [
    ["p", 1],
    ["p", 0],
    ["q", 0],
  ]);
});
