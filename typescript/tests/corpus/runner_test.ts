// The corpus conformance run: one `test` per `corpus/**/*.json` file, named
// `corpus/<Area>/<case>`, plus two meta-tests. Any load failure fails that file's test.

import { test } from "node:test";
import assert from "node:assert/strict";
import { resolve } from "node:path";
import {
  checkLoaded,
  checkSource,
  collectScenarioFiles,
  REQUIRED_AREAS,
  testName,
} from "./check.ts";
import { loadScenarioFile } from "./validate.ts";

const dirname: string | undefined = import.meta.dirname;
if (dirname === undefined) throw new Error("import.meta.dirname is unavailable");
const corpusRoot = resolve(dirname, "../../../corpus");
const files = collectScenarioFiles(corpusRoot);

test("corpus/meta/corpus-is-not-empty", () => {
  assert.ok(files.length > 0, `expected at least one scenario file under '${corpusRoot}'`);
});

test("corpus/meta/required-areas-populated", () => {
  const missing = REQUIRED_AREAS.filter(
    (area) => !files.some((f) => f.relative.startsWith(`${area}/`)),
  );
  assert.deepEqual(missing, [], `no scenario files under required areas in '${corpusRoot}'`);
});

// The runner's own `nodeLimitReached` check (specs/scenario-corpus, "The format expresses the
// created-node limit"). Synthetic scenarios go through `checkSource`, and the assertions are on
// whether the runner accepts them and what it says when it does not. Every one of these runs a
// real planning call, so the runner is judged against the planner, not against itself.

/**
 * The `Fill` world (`corpus/FORMAT.md` and the created-node-limit design): no facts, one schema
 * adding `done`, `p(a)` and `p(b)`, goal `done` plus `n` conditions `p(?v1)` to `p(?vn)`, so one
 * expansion has `3^n` children.
 */
function fillScenarioJson(n: number, options: string, expect: string): string {
  const goal = ['"done"', ...Array.from({ length: n }, (_, i) => `"p(?v${i + 1})"`)];
  return `{
    "name": "fill",
    "facts": [],
    "schemas": [ { "name": "Fill", "add": ["done", "p(a)", "p(b)"], "cost": 1 } ],
    "goal": [${goal.join(", ")}],
    "options": { "strategy": "backward"${options === "" ? "" : `, ${options}`} },
    "expect": ${expect}
  }`;
}

const checkFill = (json: string): string | undefined => checkSource("fill", "fill", json);

const NODE_LIMIT = '{ "kind": "failure", "failureKind": "nodeLimitReached" }';
const ITERATION_LIMIT = '{ "kind": "failure", "failureKind": "iterationLimitReached" }';

test("corpus/meta/node-limit-check-accepts-the-limit-the-scenario-set", () => {
  // 243 children and a limit of 5: the planner stops at 5 created, which is the limit.
  assert.equal(checkFill(fillScenarioJson(5, '"maxNodesCreated": 243', NODE_LIMIT)), undefined);
  assert.equal(checkFill(fillScenarioJson(5, '"maxNodesCreated": 5', NODE_LIMIT)), undefined);
});

test("corpus/meta/node-limit-check-accepts-the-library-default-when-none-is-set", () => {
  // No `maxNodesCreated`: the runner must require 200,000 created, which is what the planner
  // creates (3^12 = 531,441 children).
  assert.equal(checkFill(fillScenarioJson(12, "", NODE_LIMIT)), undefined);
});

test("corpus/meta/node-limit-check-rejects-a-scenario-when-the-planner-returns-the-iteration-cap", () => {
  // `maxIterations` 0 trips the iteration cap before the root is expanded.
  const message = checkFill(fillScenarioJson(2, '"maxIterations": 0', NODE_LIMIT));
  assert.ok(message !== undefined, "the runner accepted a kind mismatch");
  assert.ok(
    message.includes("nodeLimitReached") && message.includes("iterationLimitReached"),
    message,
  );
});

test("corpus/meta/node-limit-check-rejects-a-scenario-that-expects-the-iteration-cap-when-the-limit-trips", () => {
  const message = checkFill(fillScenarioJson(2, '"maxNodesCreated": 5', ITERATION_LIMIT));
  assert.ok(message !== undefined, "the runner accepted a kind mismatch");
  assert.ok(
    message.includes("iterationLimitReached") && message.includes("nodeLimitReached"),
    message,
  );
});

test("corpus/meta/node-limit-check-rejects-a-scenario-when-the-planner-returns-a-plan", () => {
  // 244 nodes are exactly enough, so the planner returns the plan.
  const message = checkFill(fillScenarioJson(5, '"maxNodesCreated": 244', NODE_LIMIT));
  assert.ok(message !== undefined, "the runner accepted a plan for a nodeLimitReached scenario");
  assert.match(message, /returned a plan/);
});

test("corpus/meta/node-limit-check-accepts-the-plan-with-exactly-enough-nodes", () => {
  // The pin is checked under eleven candidate orderings; the world has no facts, so all eleven
  // agree.
  const expect = '{ "kind": "plan", "steps": ["Fill"], "totalCost": 1, "nodesExpanded": 2 }';
  assert.equal(checkFill(fillScenarioJson(5, '"maxNodesCreated": 244', expect)), undefined);
});

test("corpus/meta/node-limit-check-accepts-a-limit-of-zero-as-the-limit-in-force", () => {
  // Zero is a limit, not "unset": the comparison is against 0 and not against the default.
  assert.equal(checkFill(fillScenarioJson(5, '"maxNodesCreated": 0', NODE_LIMIT)), undefined);
});

for (const file of files) {
  test(testName(file.relative), () => {
    const failure = checkLoaded(file.relative, loadScenarioFile(file.path));
    if (failure !== undefined) throw new Error(failure);
  });
}
