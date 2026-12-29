// Runner hardening: a malformed or unmet language conformance case is always a failure message
// naming its file (which `conformance_test.ts` turns into a failing test), never a skip. Valid
// controls prove the checks return `undefined` on success. These run in memory, so they need no
// temporary file under the shared `fixtures/language/`.

import { test } from "node:test";
import assert from "node:assert/strict";
import {
  checkLoadCaseText,
  checkWriteCaseText,
  classifyLoadEntries,
  classifyWriteEntries,
} from "./conformance.ts";

const DOCUMENT = '{ "kind": "document", "facts": [], "operators": [], "goals": [] }';

function loadCase(expect: string, extra = ""): string {
  return `{ "name": "t", ${extra} "expect": ${expect} }`;
}

function failingLoad(json: string, source = "", canonical?: string): string {
  const failure = checkLoadCaseText("t", json, source, canonical);
  assert.ok(failure !== undefined, "expected the case to fail, but it passed");
  assert.ok(failure.startsWith("load/t.json: "), `failure should name the file: ${failure}`);
  return failure;
}

function failingWrite(json: string): string {
  const failure = checkWriteCaseText("t", json);
  assert.ok(failure !== undefined, "expected the case to fail, but it passed");
  assert.ok(failure.startsWith("write/t.json: "), `failure should name the file: ${failure}`);
  return failure;
}

function writeCase(document: string, expect: string): string {
  return `{ "name": "t", "document": ${document}, "expect": ${expect} }`;
}

const EMPTY_DOCUMENT = '{ "facts": [], "operators": [], "goals": [] }';

test("language-hardening/valid controls pass", () => {
  assert.equal(checkLoadCaseText("t", loadCase(DOCUMENT, '"description": "d",'), ""), undefined);
  assert.equal(
    checkLoadCaseText(
      "t",
      loadCase(
        '{ "kind": "document", "facts": [ { "functor": "at", "args": [ { "string": "Old Tom" }, { "long": "-9223372036854775808" }, { "double": 4.5 }, { "bool": true } ] } ], "operators": [], "goals": [] }',
      ),
      'at("Old Tom", -9223372036854775808, 4.5, true).\n',
    ),
    undefined,
  );
  assert.equal(
    checkLoadCaseText(
      "t",
      loadCase(
        '{ "kind": "errors", "phase": "syntax", "errors": [ { "kind": "unexpectedEndOfText", "line": 1, "column": 2 } ] }',
      ),
      "a",
    ),
    undefined,
  );
  assert.equal(
    checkWriteCaseText("t", writeCase(EMPTY_DOCUMENT, '{ "kind": "text", "text": "" }')),
    undefined,
  );
});

test("language-hardening/malformed JSON and a wrong name fail", () => {
  assert.match(failingLoad("{ not json"), /malformed JSON/);
  assert.match(failingLoad(`${loadCase(DOCUMENT)} trailing`), /malformed JSON/);
  assert.match(failingLoad(`{ "name": "t", "name": "t", "expect": ${DOCUMENT} }`), /duplicate/);
  assert.match(
    failingLoad(`{ "name": "other", "expect": ${DOCUMENT} }`),
    /name is "other" but its file's base name is "t"/,
  );
  assert.match(failingWrite("[]"), /expected an object/);
});

test("language-hardening/unknown, missing, and mistyped properties fail at every level", () => {
  assert.match(failingLoad(loadCase(DOCUMENT, '"bogus": 1,')), /unknown property 'bogus'/);
  assert.match(failingLoad(loadCase(DOCUMENT, '"description": null,')), /description/);
  assert.match(failingLoad('{ "name": "t" }'), /missing required property 'expect'/);
  assert.match(
    failingLoad(loadCase('{ "kind": "document", "facts": [], "operators": [] }')),
    /missing required property 'goals'/,
  );
  assert.match(
    failingLoad(
      loadCase('{ "kind": "document", "facts": [], "operators": [], "goals": [], "x": 1 }'),
    ),
    /unknown property 'x'/,
  );
  assert.match(
    failingLoad(
      loadCase(
        '{ "kind": "document", "facts": [ { "functor": "a", "args": [], "arity": 0 } ], "operators": [], "goals": [] }',
      ),
    ),
    /unknown property 'arity'/,
  );
  assert.match(
    failingLoad(
      loadCase(
        '{ "kind": "document", "facts": [], "operators": [], "goals": [ { "conditions": [] } ] }',
      ),
    ),
    /missing required property 'name'/,
  );
  assert.match(failingLoad(loadCase('{ "kind": "nope" }')), /expect.kind/);
  assert.match(
    failingWrite(writeCase(EMPTY_DOCUMENT, '{ "kind": "text", "text": "", "extra": 1 }')),
    /unknown property 'extra'/,
  );
});

test("language-hardening/bad terms fail", () => {
  const withArg = (arg: string): string =>
    loadCase(
      `{ "kind": "document", "facts": [ { "functor": "f", "args": [ ${arg} ] } ], "operators": [], "goals": [] }`,
    );
  assert.match(failingLoad(withArg("{}"), "f(a).\n"), /exactly one key/);
  assert.match(
    failingLoad(withArg('{ "string": "a", "long": "1" }'), "f(a).\n"),
    /exactly one key/,
  );
  assert.match(failingLoad(withArg('{ "symbol": "a" }'), "f(a).\n"), /unknown term key/);
  assert.match(failingLoad(withArg('{ "long": 1 }'), "f(1).\n"), /expected a string/);
  assert.match(
    failingLoad(withArg('{ "long": "9223372036854775808" }'), "f(1).\n"),
    /64 signed bits/,
  );
  assert.match(
    failingLoad(withArg('{ "renamedVariable": "x" }'), "f(a).\n"),
    /renamedVariable appears only in write cases/,
  );
  assert.match(failingLoad(withArg('{ "variable": "x" }'), "f(a).\n"), /not ground/);
  assert.match(
    failingLoad(
      loadCase(
        '{ "kind": "document", "facts": [ { "functor": "a", "args": [] }, { "functor": "a", "args": [] } ], "operators": [], "goals": [] }',
      ),
      "a.\n",
    ),
    /listed twice/,
  );
});

test("language-hardening/limits are compared, and malformed ones fail", () => {
  const limits = (list: string): string =>
    loadCase(
      `{ "kind": "document", "facts": [], "limits": [ ${list} ], "operators": [], "goals": [] }`,
    );
  const one = '{ "count": 1, "key": [], "patterns": [ { "functor": "a", "args": [] } ] }';
  assert.equal(checkLoadCaseText("t", limits(one), "limit 1 a.\n"), undefined);
  assert.match(failingLoad(limits(""), "limit 1 a.\n"), /the limits differ/);
  // A case that leaves the property out expects no limit.
  assert.match(failingLoad(loadCase(DOCUMENT), "limit 1 a.\n"), /the limits differ/);
  assert.match(failingLoad(limits(one), "limit 2 a.\n"), /the limits differ/);
  assert.match(
    failingLoad(limits('{ "count": 1, "patterns": [] }'), ""),
    /missing required property 'key'/,
  );
  assert.match(
    failingLoad(limits('{ "count": 1.5, "key": [], "patterns": [] }'), ""),
    /whole number/,
  );
  assert.match(
    failingLoad(limits('{ "count": 1, "key": [], "patterns": [], "per": [] }'), ""),
    /unknown property 'per'/,
  );
  assert.match(
    failingWrite(
      writeCase(
        '{ "facts": [], "limits": [ { "count": 0, "key": [], "patterns": [] } ], "operators": [], "goals": [] }',
        '{ "kind": "text", "text": "" }',
      ),
    ),
    /malformed: the API rejects the case/,
  );
});

test("language-hardening/errors expectations are checked against the contract", () => {
  const errors = (phase: string, list: string): string =>
    loadCase(`{ "kind": "errors", "phase": "${phase}", "errors": [ ${list} ] }`);
  const at = (kind: string, line: number, column: number): string =>
    `{ "kind": "${kind}", "line": ${line}, "column": ${column} }`;
  assert.match(failingLoad(errors("lexical", at("unexpectedToken", 1, 1)), "("), /unknown phase/);
  assert.match(
    failingLoad(errors("syntax", at("unexpectedTokn", 1, 1)), "("),
    /unknown error kind/,
  );
  assert.match(
    failingLoad(errors("syntax", at("unnamedGoal", 1, 1)), "("),
    /unnamedGoal is a semantic kind in a syntax case/,
  );
  assert.match(
    failingLoad(errors("syntax", `${at("unexpectedToken", 1, 1)}, ${at("unexpectedToken", 2, 1)}`)),
    /exactly one error/,
  );
  assert.match(failingLoad(errors("semantic", "")), /at least one error/);
  assert.match(
    failingLoad(errors("semantic", `${at("unnamedGoal", 2, 1)}, ${at("unnamedGoal", 1, 1)}`)),
    /not sorted/,
  );
  assert.match(failingLoad(errors("syntax", at("unexpectedToken", 0, 1)), "("), /start at 1/);
  assert.match(
    failingLoad(errors("syntax", at("unexpectedToken", 1, 1)), "(", "x"),
    /an errors case has a .canonical.plant/,
  );
});

test("language-hardening/an unmet expectation is a failure, not a pass", () => {
  const wrongColumn = loadCase(
    '{ "kind": "errors", "phase": "syntax", "errors": [ { "kind": "unexpectedEndOfText", "line": 1, "column": 3 } ] }',
  );
  assert.match(
    failingLoad(wrongColumn, "a"),
    /unexpectedEndOfText@1:3.*\n.*unexpectedEndOfText@1:2/,
  );
  assert.match(failingLoad(loadCase(DOCUMENT), "a."), /initial state differs/);
  assert.match(failingLoad(loadCase(DOCUMENT), "("), /expected a document, but loading failed/);
  // The source is not canonical and no .canonical.plant says what the writer should produce.
  assert.match(
    failingLoad(
      loadCase(
        '{ "kind": "document", "facts": [ { "functor": "a", "args": [] } ], "operators": [], "goals": [] }',
      ),
      "a .",
    ),
    /written text differs from the source/,
  );
  assert.match(
    failingLoad(loadCase(DOCUMENT), "", ""),
    /matches the source byte for byte; delete it/,
  );
  const cost = (value: string): string =>
    loadCase(
      `{ "kind": "document", "facts": [], "operators": [ { "name": "Wait", "parameters": [], "cost": ${value}, "needs": [], "adds": [], "drops": [] } ], "goals": [] }`,
    );
  assert.match(failingLoad(cost("2"), "operator Wait.\n"), /operator 0 differs/);
  assert.match(
    failingLoad(cost('{ "host": true }'), "operator Wait.\n"),
    /host cost appears only in write cases/,
  );
  assert.match(failingLoad(cost("-1"), "operator Wait.\n"), /cost/);
});

test("language-hardening/write expectations are checked", () => {
  assert.match(
    failingWrite(writeCase(EMPTY_DOCUMENT, '{ "kind": "text", "text": "x" }')),
    /written text differs/,
  );
  assert.match(
    failingWrite(
      writeCase(EMPTY_DOCUMENT, '{ "kind": "writeError", "errorKind": "unwritableCost" }'),
    ),
    /expected unwritableCost, but writing succeeded/,
  );
  assert.match(
    failingWrite(writeCase(EMPTY_DOCUMENT, '{ "kind": "writeError", "errorKind": "unwritable" }')),
    /unknown write error kind/,
  );
  const host = writeCase(
    '{ "facts": [], "operators": [ { "name": "Wait", "parameters": [], "cost": { "host": true }, "needs": [], "adds": [], "drops": [] } ], "goals": [] }',
    '{ "kind": "writeError", "errorKind": "unwritableName" }',
  );
  assert.match(failingWrite(host), /expected unwritableName, got unwritableCost/);
  const hostFalse = writeCase(
    '{ "facts": [], "operators": [ { "name": "Wait", "parameters": [], "cost": { "host": false }, "needs": [], "adds": [], "drops": [] } ], "goals": [] }',
    '{ "kind": "writeError", "errorKind": "unwritableCost" }',
  );
  assert.match(failingWrite(hostFalse), /a host cost is written/);
});

test("language-hardening/a malformed comparison or sum fails", () => {
  const goal = (comparison: string, conditions = "[]"): string =>
    failingWrite(
      writeCase(
        `{ "facts": [], "operators": [], "goals": [ { "name": null, "conditions": ${conditions}, "comparisons": [ ${comparison} ] } ] }`,
        '{ "kind": "text", "text": "" }',
      ),
    );
  const comparison = (left: string, relation = "<"): string =>
    `{ "left": ${left}, "relation": "${relation}", "right": { "long": "1" } }`;
  const sum = (rest: string): string => `{ "sum": { "first": { "long": "1" }, "rest": ${rest} } }`;

  assert.match(goal(comparison('{ "long": "1" }', "=")), /unknown relation "="/);
  assert.match(goal(comparison('{ "string": "a" }')), /the operand .* is not a number/);
  assert.match(goal(comparison('{ "variable": "x" }')), /malformed: the API rejects the case/);
  assert.match(goal(comparison(sum("[]"))), /a sum has at least two operands/);
  assert.match(
    goal(comparison(sum('[ { "sign": "*", "operand": { "long": "1" } } ]'))),
    /unknown sign "\*"/,
  );
  assert.match(
    goal(comparison(sum('[ { "sign": "+", "operand": { "bool": true } } ]'))),
    /the operand true is not a number/,
  );
  const nested = sum('[ { "sign": "+", "operand": { "long": "1" } } ]');
  assert.match(
    goal(comparison(sum(`[ { "sign": "+", "operand": ${nested} } ]`))),
    /a sum appears only in adds and in a comparison/,
  );
  assert.match(
    goal(comparison('{ "long": "1" }'), `[ { "functor": "n", "args": [ ${nested} ] } ]`),
    /a sum appears only in adds and in a comparison/,
  );
});

test("language-hardening/a document the API rejects is a malformed case", () => {
  const unnamed = writeCase(
    '{ "facts": [], "operators": [], "goals": [ { "name": null, "conditions": [] }, { "name": null, "conditions": [] } ] }',
    '{ "kind": "text", "text": "" }',
  );
  assert.match(failingWrite(unnamed), /malformed: the API rejects the case/);
  const unused = writeCase(
    '{ "facts": [], "operators": [ { "name": "Idle", "parameters": ["x"], "cost": 1, "needs": [], "adds": [], "drops": [] } ], "goals": [] }',
    '{ "kind": "text", "text": "" }',
  );
  assert.match(failingWrite(unused), /malformed: the API rejects the case/);
});

test("language-hardening/a blank string is a malformed write case, under any expectation", () => {
  const blank = (value: string, expect: string): string =>
    writeCase(
      `{ "facts": [ { "functor": "label", "args": [ { "string": ${JSON.stringify(value)} } ] } ], "operators": [], "goals": [] }`,
      expect,
    );
  // `Constant.string` rejects a blank value, so no document holds it; there is no write error
  // kind for it, so nothing excuses the case.
  for (const value of [" ", ""]) {
    assert.match(
      failingWrite(blank(value, '{ "kind": "writeError", "errorKind": "unwritableName" }')),
      /malformed/,
    );
    assert.match(failingWrite(blank(value, '{ "kind": "text", "text": "" }')), /malformed/);
  }
  // `unwritableString` is no longer a write error kind.
  assert.match(
    failingWrite(blank("a", '{ "kind": "writeError", "errorKind": "unwritableString" }')),
    /unknown write error kind/,
  );
});

test("language-hardening/discovery pairs files into cases and reports every stray file", () => {
  const entry = (name: string, isDirectory = false): { name: string; isDirectory: boolean } => ({
    name,
    isDirectory,
  });
  const load = classifyLoadEntries("/l", [
    entry("b.plant"),
    entry("a.json"),
    entry("a.plant"),
    entry("a.canonical.plant"),
    entry("b.json"),
    entry("only-json.json"),
    entry("only-plant.plant"),
    entry("orphan.canonical.plant"),
    entry("notes.txt"),
    entry("nested", true),
  ]);
  assert.deepEqual(
    load.cases.map((c) => [c.name, c.canonical !== undefined]),
    [
      ["a", true],
      ["b", false],
    ],
  );
  assert.deepEqual(load.problems.map((p) => p.file).sort(), [
    "load/nested",
    "load/notes.txt",
    "load/only-json.json",
    "load/only-plant.plant",
    "load/orphan.canonical.plant",
  ]);
  const write = classifyWriteEntries("/w", [
    entry("a.json"),
    entry("b.plant"),
    entry("d.json", true),
  ]);
  assert.deepEqual(
    write.cases.map((c) => c.name),
    ["a"],
  );
  assert.deepEqual(
    write.problems.map((p) => p.file),
    ["write/b.plant", "write/d.json"],
  );
});
