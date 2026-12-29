// Runner hardening: a malformed scenario is always surfaced as a failure message (which
// `runner_test.ts` turns into a thrown, failing test), never dropped and never treated as
// "nothing to check". A valid control proves the checker does return `undefined` on success.

import { test } from "node:test";
import assert from "node:assert/strict";
import { resolve } from "node:path";
import { checkSource, classifyEntry, collectScenarioFiles, testName } from "./check.ts";

function failing(json: string, expectedName = "t"): string {
  const failure = checkSource("t.json", expectedName, json);
  assert.ok(failure !== undefined, "expected the malformed scenario to fail, but it passed");
  assert.ok(failure.includes("t.json"), `failure should name the file: ${failure}`);
  return failure;
}

const BASE = (extra: string, expect = '{ "kind": "alreadySatisfied" }'): string => {
  const named = extra.includes('"options": {')
    ? extra.replace('"options": {', '"options": { "strategy": "backward",')
    : `${extra} "options": { "strategy": "backward" },`;
  return `{ "name": "t", ${named} "expect": ${expect} }`;
};

test("hardening/a valid scenario passes the checker", () => {
  assert.equal(checkSource("t.json", "t", BASE("")), undefined);
  assert.equal(
    checkSource(
      "t.json",
      "t",
      `{ "name": "t", "facts": ["a"], "schemas": [ { "name": "Go", "preconditions": ["a"], "add": ["b"] } ],
        "goal": ["b"], "options": { "strategy": "backward" }, "expect": { "kind": "plan", "steps": ["Go"], "totalCost": 1, "length": 1 } }`,
    ),
    undefined,
  );
});

test("hardening/malformed JSON fails", () => {
  assert.match(failing("{ this is not valid json"), /malformed JSON/);
  assert.match(failing(""), /malformed JSON/);
});

test("hardening/an unknown field fails at every level", () => {
  assert.match(failing(BASE('"notAField": true,')), /notAField/);
  assert.match(failing(BASE('"schemas": [ { "name": "S", "bogus": 1 } ],')), /bogus/);
  assert.match(failing(BASE('"options": { "maxIteratons": 5 },')), /maxIteratons/);
  assert.match(failing(BASE("", '{ "kind": "plan", "step": ["X"] }')), /step/);
  assert.match(
    failing(BASE('"schemas": [ { "name": "S", "cost": { "fn": "argumentKnown", "extra": 1 } } ],')),
    /extra/,
  );
});

test("hardening/a bad term string fails", () => {
  assert.match(failing(BASE('"facts": ["f(g(x))"],')), /f\(g\(x\)\)/);
  assert.match(failing(BASE('"goal": ["f("],')), /goal/);
});

test("hardening/a name that does not match the file name fails", () => {
  assert.match(failing(BASE(""), "other-name"), /does not match/);
});

test("hardening/a non-ground fact fails", () => {
  assert.match(failing(BASE('"facts": ["mature(?tree)"],')), /\?tree/);
});

test("hardening/a bad cost fails", () => {
  assert.match(failing(BASE('"schemas": [ { "name": "S", "cost": -1 } ],')), /cost/);
  assert.match(
    failing(
      BASE(
        '"schemas": [ { "name": "S", "cost": { "fn": "nope", "parameter": "?g", "unknown": 1, "known": 1 } } ],',
      ),
    ),
    /unknown cost function/,
  );
});

test("hardening/nodesExpanded on alreadySatisfied fails", () => {
  assert.match(
    failing(BASE("", '{ "kind": "alreadySatisfied", "nodesExpanded": 0 }')),
    /nodesExpanded/,
  );
});

test("hardening/a wrong expectation is a failure, not a pass", () => {
  const wrongKind = checkSource(
    "t.json",
    "t",
    BASE('"goal": ["unreachable"],', '{ "kind": "plan", "length": 1 }'),
  );
  assert.ok(wrongKind?.includes("expected a plan"));
  const wrongPin = checkSource(
    "t.json",
    "t",
    `{ "name": "t", "facts": ["a"], "schemas": [ { "name": "Go", "preconditions": ["a"], "add": ["b"] } ],
      "goal": ["b"], "options": { "strategy": "backward" }, "expect": { "kind": "plan", "length": 1, "nodesExpanded": 999 } }`,
  );
  assert.ok(wrongPin?.includes("ordering 'default'"), String(wrongPin));
});

test("hardening/the walk enumerates every json file without content filtering", () => {
  const root = resolve(import.meta.dirname ?? ".", "../../../corpus");
  const files = collectScenarioFiles(root);
  const relatives = files.map((f) => f.relative);
  assert.deepEqual([...relatives].sort(), relatives, "ordinal order");
  assert.ok(relatives.includes("Domains/firewood-basic.json"));
  assert.equal(testName("Domains/firewood-basic.json"), "corpus/Domains/firewood-basic");
});

test("hardening/nodesExpanded on schemaRejection fails", () => {
  assert.match(
    failing(
      BASE(
        "",
        '{ "kind": "schemaRejection", "errorKinds": ["unusedParameter"], "nodesExpanded": 0 }',
      ),
    ),
    /nodesExpanded.*schemaRejection/,
  );
});

test("hardening/a non-integer or negative nodesExpanded fails", () => {
  assert.match(
    failing(BASE("", '{ "kind": "plan", "length": 0, "nodesExpanded": 4.5 }')),
    /integer/,
  );
  assert.match(
    failing(BASE("", '{ "kind": "plan", "length": 0, "nodesExpanded": -1 }')),
    /must be non-negative/,
  );
});

test("hardening/steps differing only by constant kind say so in the message", () => {
  const failure = checkSource(
    "t.json",
    "t",
    `{ "name": "t", "facts": ["p(1)"],
      "schemas": [ { "name": "Go", "parameters": ["?x"], "preconditions": ["p(?x)"], "add": ["done"] } ],
      "goal": ["done"], "options": { "strategy": "backward" }, "expect": { "kind": "plan", "steps": ["Go(1.0)"] } }`,
  );
  assert.ok(failure !== undefined);
  assert.ok(failure.includes("Go(1:double)") && failure.includes("Go(1:long)"), failure);
});

test("hardening/the walk follows symlinked directories and fails loudly on broken symlinks", () => {
  const entry = (
    name: string,
    kind: "dir" | "file" | "link",
  ): { name: string; isDirectory: boolean; isSymlink: boolean } => ({
    name,
    isDirectory: kind === "dir",
    isSymlink: kind === "link",
  });
  const stat = (path: string): { isDirectory: boolean } => {
    if (path === "linkdir") return { isDirectory: true };
    if (path === "linkfile.json") return { isDirectory: false };
    throw new Error("dangling");
  };
  assert.equal(classifyEntry(entry("sub", "dir"), stat, "sub"), "directory");
  assert.equal(classifyEntry(entry("linkdir", "link"), stat, "linkdir"), "directory");
  assert.equal(classifyEntry(entry("linkfile.json", "link"), stat, "linkfile.json"), "scenario");
  assert.equal(classifyEntry(entry("a.json", "file"), stat, "a.json"), "scenario");
  assert.equal(classifyEntry(entry("notes.txt", "file"), stat, "notes.txt"), "ignore");
  // A dangling .json symlink is still a scenario, so loading it fails as a test.
  assert.equal(classifyEntry(entry("gone.json", "link"), stat, "gone.json"), "scenario");
  // A dangling non-.json symlink might have been a directory: throw rather than skip.
  assert.throws(() => classifyEntry(entry("gone", "link"), stat, "gone"), /cannot resolve symlink/);
});
