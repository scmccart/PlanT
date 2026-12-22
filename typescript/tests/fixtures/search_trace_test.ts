// The shared search-trace fixtures (`fixtures/search-trace/`): one test per case, plus checks that
// the set covers every event kind and that a mismatch is reported usefully.

import { test } from "node:test";
import assert from "node:assert/strict";
import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import { collectScenarioFiles } from "../corpus/check.ts";
import { loadScenarioFile } from "../corpus/validate.ts";
import { parseTraceCase, runTrace, traceMismatch } from "./search_trace.ts";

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

for (const trace of cases) {
  test(`search-trace/${trace.name}`, () => {
    const path = scenarios.get(trace.scenario);
    assert.ok(path !== undefined, `no corpus scenario named '${trace.scenario}'`);
    const scenario = loadScenarioFile(path);
    assert.ok(scenario.ok);
    const actual = runTrace(scenario.value, trace.options);
    assert.equal(traceMismatch(trace.name, trace.events, actual), undefined);
  });
}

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
    ...["deletesNeeded", "violatesConstraint", "planLengthLimit"],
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
