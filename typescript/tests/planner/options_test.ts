import { test } from "node:test";
import assert from "node:assert/strict";
import { PlannerOptions, type PlannerOptionsError } from "../../src/planner/options.ts";
import { unsatisfiedConditionCount } from "../../src/planner/heuristics.ts";

function unwrap(r: ReturnType<typeof PlannerOptions.create>): PlannerOptions {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
function rejected(r: ReturnType<typeof PlannerOptions.create>): PlannerOptionsError {
  if (r.ok) throw new Error("expected err");
  return r.error;
}

test("defaults", () => {
  const d = PlannerOptions.DEFAULT;
  assert.equal(d.maxIterations, 20_000);
  assert.equal(d.maxNodesCreated, 200_000);
  assert.equal(d.timeoutMs, undefined);
  assert.equal(d.maxPlanLength, undefined);
  assert.equal(d.branchOverTiedConditions, false);
  assert.equal(d.heuristic, unsatisfiedConditionCount);
  assert.equal(d.candidateOrdering, undefined);
  assert.equal(d.signal, undefined);
  assert.equal(typeof d.clock(), "number");
});

test("create with no options equals the defaults", () => {
  const o = unwrap(PlannerOptions.create());
  assert.equal(o.maxIterations, 20_000);
  assert.equal(o.maxNodesCreated, 200_000);
  assert.equal(o.timeoutMs, undefined);
  assert.equal(o.maxPlanLength, undefined);
  assert.equal(o.branchOverTiedConditions, false);
});

test("create applies supplied values", () => {
  const signal = new AbortController().signal;
  const clock = (): number => 7;
  const heuristic = (): number => 0;
  const ordering = (): number => 0;
  const o = unwrap(
    PlannerOptions.create({
      maxIterations: 5,
      maxNodesCreated: 243,
      timeoutMs: 10,
      maxPlanLength: 3,
      branchOverTiedConditions: true,
      heuristic,
      candidateOrdering: ordering,
      clock,
      signal,
    }),
  );
  assert.equal(o.maxIterations, 5);
  assert.equal(o.maxNodesCreated, 243);
  assert.equal(o.timeoutMs, 10);
  assert.equal(o.maxPlanLength, 3);
  assert.equal(o.branchOverTiedConditions, true);
  assert.equal(o.heuristic, heuristic);
  assert.equal(o.candidateOrdering, ordering);
  assert.equal(o.clock, clock);
  assert.equal(o.signal, signal);
});

test("zero is a valid bound", () => {
  const o = unwrap(
    PlannerOptions.create({ maxIterations: 0, maxNodesCreated: 0, timeoutMs: 0, maxPlanLength: 0 }),
  );
  assert.equal(o.maxIterations, 0);
  // A limit of zero is a limit, not "unbounded".
  assert.equal(o.maxNodesCreated, 0);
  assert.equal(o.timeoutMs, 0);
  assert.equal(o.maxPlanLength, 0);
});

test("null maxIterations means unbounded", () => {
  assert.equal(unwrap(PlannerOptions.create({ maxIterations: null })).maxIterations, undefined);
});

test("null maxNodesCreated removes the limit, and the other bounds are untouched", () => {
  const o = unwrap(PlannerOptions.create({ maxNodesCreated: null }));
  assert.equal(o.maxNodesCreated, undefined);
  assert.equal(o.maxIterations, 20_000);
  assert.equal(o.timeoutMs, undefined);
  assert.equal(o.maxPlanLength, undefined);
});

test("setting maxNodesCreated leaves the other bounds alone", () => {
  const o = unwrap(PlannerOptions.create({ maxNodesCreated: 7 }));
  assert.equal(o.maxNodesCreated, 7);
  assert.equal(o.maxIterations, 20_000);
  assert.equal(o.timeoutMs, undefined);
  assert.equal(o.maxPlanLength, undefined);
});

test("maxSelectionRevisits takes zero, a positive value, or null for no limit", () => {
  assert.equal(PlannerOptions.DEFAULT.maxSelectionRevisits, undefined);
  for (const value of [0, 3]) {
    const o = unwrap(PlannerOptions.create({ maxSelectionRevisits: value }));
    assert.equal(o.maxSelectionRevisits, value);
    assert.equal(o.maxIterations, 20_000);
  }
  assert.equal(
    unwrap(PlannerOptions.create({ maxSelectionRevisits: null })).maxSelectionRevisits,
    undefined,
  );
});

test("negative bounds are rejected as values", () => {
  for (const option of [
    "maxIterations",
    "maxNodesCreated",
    "timeoutMs",
    "maxPlanLength",
    "maxSelectionRevisits",
  ] as const) {
    for (const value of [-1, Number.NEGATIVE_INFINITY]) {
      const e = rejected(PlannerOptions.create({ [option]: value }));
      assert.equal(e.kind, "negativeBound");
      assert.equal(e.option, option);
      assert.match(e.message, new RegExp(option));
    }
  }
});

test("fractional and non-finite bounds are rejected as values", () => {
  for (const option of [
    "maxIterations",
    "maxNodesCreated",
    "timeoutMs",
    "maxPlanLength",
    "maxSelectionRevisits",
  ] as const) {
    for (const value of [1.5, Number.NaN, Number.POSITIVE_INFINITY]) {
      const e = rejected(PlannerOptions.create({ [option]: value }));
      assert.equal(e.kind, "nonIntegerBound");
      assert.equal(e.option, option);
    }
  }
});

test("options are frozen", () => {
  assert.ok(Object.isFrozen(PlannerOptions.DEFAULT));
  assert.ok(Object.isFrozen(rejected(PlannerOptions.create({ maxIterations: -1 }))));
});
