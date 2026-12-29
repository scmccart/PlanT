// How the corpus loader reads limits and what a failure says about one (`corpus/FORMAT.md`, "Limit
// shape"). The other loader rules are covered in `validate_test.ts`.

import { test } from "node:test";
import assert from "node:assert/strict";
import { SchemaSet } from "../../src/planner/schema_set.ts";
import type { Scenario } from "./model.ts";
import { loadScenarioStr } from "./validate.ts";

const ONE_PLACE = '{ "count": 1, "patterns": ["at(robot, ?room)"] }';

const json = (limits: string, expect: string): string =>
  `{ "name": "t", "limits": [${limits}], "options": { "strategy": "backward" }, "expect": { ${expect} } }`;

function load(limits: string, expect = '"kind": "alreadySatisfied"'): Scenario {
  const loaded = loadScenarioStr("t.json", "t", json(limits, expect));
  assert.ok(loaded.ok, loaded.ok ? "" : String(loaded.error));
  return loaded.value;
}

function rejection(limits: string, expect = '"kind": "alreadySatisfied"'): string {
  const loaded = loadScenarioStr("t.json", "t", json(limits, expect));
  assert.ok(!loaded.ok, `expected a rejection of ${limits} with ${expect}`);
  return String(loaded.error);
}

test("validate/limits are read with their key and patterns", () => {
  const scenario = load(
    `{ "count": 2, "key": ["?item"], "patterns": ["in(?item, ?room)", "holding(?item)"] },
     { "count": 1, "key": null, "patterns": ["handEmpty"] }`,
  );
  assert.deepEqual(scenario.limits.map(String), [
    "limit 2 per ?item in(?item, ?room), holding(?item)",
    "limit 1 handEmpty",
  ]);
});

// Registration judges them, so that a scenario can expect the rejection.
test("validate/a malformed limit loads as data", () => {
  const scenario = load(
    '{ "count": 0 }',
    '"kind": "schemaRejection", "errorKinds": ["limitCountOutOfRange", "limitWithoutPattern"]',
  );
  const registered = SchemaSet.create(scenario.schemas, scenario.limits);
  assert.ok(!registered.ok);
  assert.deepEqual(
    registered.error.errors.map((e) => e.kind),
    ["limitCountOutOfRange", "limitWithoutPattern"],
  );
});

test("validate/a limit that is not data is rejected", () => {
  const cases: ReadonlyArray<readonly [string, string]> = [
    ["null", "limit entry is null"],
    ['{ "patterns": ["a"] }', "missing its 'count'"],
    ['{ "count": -1, "patterns": ["a"] }', "not -1"],
    ['{ "count": 2147483648, "patterns": ["a"] }', "not 2147483648"],
    ['{ "count": 1.5, "patterns": ["a"] }', "malformed JSON"],
    ['{ "count": 1, "pattern": ["a"] }', "malformed JSON"],
    ['{ "count": 1, "key": ["item"], "patterns": ["a"] }', "must be a '?variable'"],
    ['{ "count": 1, "patterns": ["a("] }', "limit pattern"],
  ];
  for (const [limit, expected] of cases) {
    const detail = rejection(limit);
    assert.ok(detail.includes(expected), `${limit}: ${detail}`);
  }
});

test("validate/a broken-limit expectation keeps its positions", () => {
  const scenario = load(
    ONE_PLACE,
    '"kind": "failure", "failureKind": "limitBroken", "brokenLimit": 0, "brokenAtStep": 2',
  );
  assert.ok(scenario.expectation.kind === "failure");
  assert.equal(scenario.expectation.failureKind, "limitBroken");
  assert.equal(scenario.expectation.brokenLimit, 0);
  assert.equal(scenario.expectation.brokenAtStep, 2);
});

test("validate/a broken-limit expectation out of place is rejected", () => {
  const cases: ReadonlyArray<readonly [string, string]> = [
    ['"failureKind": "limitBroken"', "is required"],
    ['"failureKind": "limitBroken", "brokenLimit": 1', "not the position of a limit"],
    ['"failureKind": "limitBroken", "brokenLimit": -1', "non-negative"],
    ['"failureKind": "timeoutReached", "brokenLimit": 0', "'brokenLimit' is only meaningful"],
    [
      '"failureKind": "searchExhausted", "brokenLimit": 0, "brokenAtStep": 0',
      "'brokenAtStep' is only meaningful",
    ],
  ];
  for (const [expect, expected] of cases) {
    const detail = rejection(ONE_PLACE, `"kind": "failure", ${expect}`);
    assert.ok(detail.includes(expected), `${expect}: ${detail}`);
  }
});
