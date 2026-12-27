// What fails a run, on made-up outcomes (`fixtures/solve-rate/README.md`, "What a run checks").

import assert from "node:assert/strict";
import { test } from "node:test";
import { compare } from "./compare.ts";
import { atStart, can, cannot, failed, invalid, solved } from "./support.ts";

test("solve-rate/compare/the baseline's goals solved passes", () => {
  const goals = [can(["a"], 3), cannot("b"), atStart("c"), can(["d"], 1)];
  const outcomes = [solved(3), failed("searchExhausted"), undefined, failed("searchExhausted")];
  assert.deepEqual(compare(goals, [["a"]], outcomes), []);
});

test("solve-rate/compare/a lost goal fails, naming the goal and the failure kind", () => {
  const found = compare([can(["a", "b"], 3)], [["a", "b"]], [failed("iterationLimitReached")]);
  assert.deepEqual(found, ['lost ["a", "b"]: iterationLimitReached']);
});

test("solve-rate/compare/a gained goal fails, naming the goal", () => {
  assert.deepEqual(compare([can(["a"], 3)], [], [solved(3)]), ['gained ["a"]']);
});

test("solve-rate/compare/every goal gained and lost is listed", () => {
  const goals = [can(["a"], 1), can(["b"], 1), can(["c"], 1)];
  const outcomes = [failed("nodeLimitReached"), solved(1), solved(1)];
  assert.deepEqual(compare(goals, [["a"]], outcomes), [
    'lost ["a"]: nodeLimitReached',
    'gained ["b"]',
    'gained ["c"]',
  ]);
});

test("solve-rate/compare/an invalid plan fails, whether or not the baseline lists the goal", () => {
  const detail = 'invalid plan for ["a"]: stepNotApplicable';
  assert.deepEqual(compare([can(["a"], 1)], [], [invalid()]), [detail]);
  assert.deepEqual(compare([can(["a"], 1)], [["a"]], [invalid()]), [
    'lost ["a"]: invalid plan: stepNotApplicable',
    detail,
  ]);
});

test("solve-rate/compare/a plan for an impossible goal fails", () => {
  const found = compare([cannot("a")], [["a"]], [solved(1)]);
  assert.deepEqual(found, ['plan for the impossible goal ["a"]: the reference is contradicted']);
});

test("solve-rate/compare/a plan below the least cost fails", () => {
  const found = compare([can(["a"], 5)], [["a"]], [solved(4)]);
  assert.deepEqual(found, [
    'plan for ["a"] costs 4, below the least cost 5: the reference is contradicted',
  ]);
});

test("solve-rate/compare/a plan above the least cost passes", () => {
  assert.deepEqual(compare([can(["a"], 5)], [["a"]], [solved(9)]), []);
});

test("solve-rate/compare/with no baseline the reference is still checked", () => {
  const goals = [can(["a"], 1), cannot("b")];
  assert.deepEqual(compare(goals, undefined, [solved(1), solved(1)]), [
    'plan for the impossible goal ["b"]: the reference is contradicted',
  ]);
});
