// The shared search-trace fixtures (`fixtures/search-trace/`): one test per case, planned once per
// run the README requires, plus checks that the set covers every event kind and that a mismatch is
// reported usefully.

import { test } from "node:test";
import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { compareCanonical, type GroundFact } from "../../src/unification/mod.ts";
import { collectScenarioFiles } from "../corpus/check.ts";
import type { Scenario } from "../corpus/model.ts";
import { loadScenarioFile } from "../corpus/validate.ts";
import {
  countMismatch,
  parseTraceCase,
  runMismatch,
  runTrace,
  TRACE_RUNS,
  type TraceCase,
  traceMismatch,
} from "./search_trace.ts";

const dirname: string | undefined = import.meta.dirname;
if (dirname === undefined) throw new Error("import.meta.dirname is unavailable");
const root = resolve(dirname, "../../..");
const scenarios = new Map(
  collectScenarioFiles(`${root}/corpus`).map((file) => [
    file.relative.slice(file.relative.lastIndexOf("/") + 1, -".json".length),
    file.path,
  ]),
);
const directory = `${root}/fixtures/search-trace`;
const cases = readdirSync(directory)
  .filter((name) => name.endsWith(".json"))
  .sort()
  .map((name) => ({ name, ...parseTraceCase(name, readFileSync(`${directory}/${name}`, "utf8")) }));

function scenarioOf(trace: TraceCase): Scenario {
  const path = scenarios.get(trace.scenario);
  assert.ok(path !== undefined, `no corpus scenario named '${trace.scenario}'`);
  const scenario = loadScenarioFile(path);
  assert.ok(scenario.ok, `corpus scenario '${trace.scenario}' did not load`);
  return scenario.value;
}

function caseNamed(name: string): TraceCase & { readonly name: string } {
  const found = cases.find((trace) => trace.name === name);
  assert.ok(found !== undefined, `no fixture named '${name}'`);
  return found;
}

// README, "Running a case", step 3: every case is planned under each run, and each run's events
// are compared with `events`.
for (const trace of cases) {
  test(`search-trace/${trace.name}`, async (t) => {
    const scenario = scenarioOf(trace);
    for (const run of TRACE_RUNS) {
      await t.test(run.label, () => {
        assert.equal(runMismatch(trace.name, trace, scenario, run), undefined);
      });
    }
  });
}

test("search-trace/every case is planned under the canonical order and with no ordering", () => {
  assert.deepEqual(
    TRACE_RUNS.map((run) => [run.label, run.candidateOrdering]),
    [
      ["canonical order, ascending", compareCanonical],
      ["no candidate ordering", undefined],
    ],
  );
});

test("search-trace/a mismatch names the case, the run, and the first differing event", () => {
  // `firewood-basic` resolves `mature(?tree)` against two facts. An ordering that tries them the
  // other way round first differs at the first of those two resolves, event 15 counting from 0.
  const trace = caseNamed("firewood-basic.json");
  const descending = {
    label: "canonical order, descending",
    candidateOrdering: (x: GroundFact, y: GroundFact): number => compareCanonical(y, x),
  };

  const message = runMismatch(trace.name, trace, scenarioOf(trace), descending) ?? "";

  assert.equal(
    message,
    "firewood-basic.json (canonical order, descending): event 15 differs: " +
      `expected ${JSON.stringify(trace.events[15])}, ` +
      `got ${JSON.stringify({ ...trace.events[15], fact: "mature(oak3)" })}`,
  );
});

test("search-trace/the cases cover every event kind and reason", () => {
  const seen = new Set<unknown>();
  for (const event of cases.flatMap((c) => c.events)) {
    seen.add(Object.keys(event)[0]);
    if (event.reason !== undefined) seen.add(event.reason);
    if (event.created !== undefined) seen.add("fact" in event ? "resolved" : "regressed");
    if (event.rejected !== undefined) seen.add("fact" in event ? "fact" : "operator");
    if (Array.isArray(event.supplied) && event.supplied.length > 0) seen.add("supplied");
  }
  const required = [
    ...["created", "expanded", "selected", "rejected", "accepted", "skipped"],
    ...["resolved", "regressed", "supplied", "fact", "operator"],
    ...["deletesNeeded", "violatesConstraint", "breaksLimit", "planLengthLimit"],
  ];
  assert.deepEqual(
    required.filter((kind) => !seen.has(kind)),
    [],
  );
});

test("search-trace/a mismatch names the case and the first differing event", () => {
  const a = { expanded: 0 };
  assert.equal(
    traceMismatch("case.json", [a, { expanded: 1 }], [a, { expanded: 2 }]),
    'case.json: event 1 differs: expected {"expanded":1}, got {"expanded":2}',
  );
  assert.match(traceMismatch("case.json", [a], []) ?? "", /event 0 differs: .* got no event/);
});

test("search-trace/a malformed fixture is rejected", () => {
  assert.throws(() => parseTraceCase("x", '{"scenario":"a","description":"b","events":[],"z":1}'));
  assert.throws(() => parseTraceCase("x", '{"scenario":"a","events":[]}'));
});

// README, "Running a case", step 5: the node-creation events are counted and compared with the
// outcome's nodes created, for each run.

test("search-trace/every run of every case creates as many nodes as it has creation events", () => {
  for (const trace of cases) {
    const scenario = scenarioOf(trace);
    for (const run of TRACE_RUNS) {
      const result = runTrace(scenario, trace.options, run.candidateOrdering);
      assert.equal(result.creationEvents, result.nodesCreated, `${trace.name} (${run.label})`);
      assert.ok(result.creationEvents > 0 || trace.events.length === 0, trace.name);
    }
  }
});

test("search-trace/a count that differs names the case, the run, and both numbers", () => {
  assert.equal(countMismatch("case.json (canonical order, ascending)", 12, 12), undefined);
  assert.equal(
    countMismatch("case.json (canonical order, ascending)", 12, 11),
    "case.json (canonical order, ascending): 12 node-creation events but nodesCreated is 11",
  );
  assert.equal(
    countMismatch("case.json (no candidate ordering)", 0, 1),
    "case.json (no candidate ordering): 0 node-creation events but nodesCreated is 1",
  );
});

test("search-trace/a case can override maxNodesCreated, and the count still agrees", () => {
  // `firewood-basic` with a limit of 4 stops inside the first expansions: four nodes created, four
  // creation events, whatever the ordering.
  const trace = caseNamed("firewood-basic.json");
  const scenario = scenarioOf(trace);
  const parsed = parseTraceCase(
    "x",
    '{"scenario":"firewood-basic","description":"d","options":{"maxNodesCreated":4},"events":[]}',
  );
  assert.equal(parsed.options.maxNodesCreated, 4);
  for (const run of TRACE_RUNS) {
    const result = runTrace(scenario, parsed.options, run.candidateOrdering);
    assert.equal(result.nodesCreated, 4, run.label);
    assert.equal(result.creationEvents, 4, run.label);
    assert.equal(countMismatch(run.label, result.creationEvents, result.nodesCreated), undefined);
  }
});

test("search-trace/a negative maxNodesCreated override fails the run and names the option", () => {
  const trace = caseNamed("firewood-basic.json");
  assert.throws(
    () => runTrace(scenarioOf(trace), { maxNodesCreated: -4 }, compareCanonical),
    /maxNodesCreated/,
  );
});
