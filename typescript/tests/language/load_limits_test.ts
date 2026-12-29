// Limits in the language (`docs/designs/language.md`; the `domain-language` spec's limit
// requirements): loading, the syntax table's limit rows, registration errors, the error kinds,
// document equality, and writing.

import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/mod.ts";
import { loadError } from "../../src/language/error.ts";
import {
  Document,
  load,
  type LoadErrorKind,
  type LoadPhase,
  write,
} from "../../src/language/mod.ts";
import { Limit, SchemaSet } from "../../src/planner/mod.ts";
import { fact, unwrap, v } from "../helpers.ts";
import { loaded, semanticErrors, syntaxError } from "./helpers.ts";

const limitsOf = (text: string): string[] => loaded(text).schemas.limits.map(String);

test("load-limits/the error kinds are the design's 28, 9 of them semantic", () => {
  // A record, so that the compiler rejects a kind missing here or unknown to the loader.
  const phases: Record<LoadErrorKind, LoadPhase> = {
    unexpectedCharacter: "syntax",
    unexpectedToken: "syntax",
    unexpectedEndOfText: "syntax",
    unterminatedString: "syntax",
    invalidEscape: "syntax",
    blankString: "syntax",
    malformedNumber: "syntax",
    integerOutOfRange: "syntax",
    numberOutOfRange: "syntax",
    reservedWord: "syntax",
    rulesNotSupported: "syntax",
    nestedTerm: "syntax",
    emptyArguments: "syntax",
    nonGroundFact: "syntax",
    parameterNotVariable: "syntax",
    duplicateSection: "syntax",
    invalidCost: "syntax",
    invalidLimit: "syntax",
    expressionNotAllowed: "syntax",
    unnamedGoal: "semantic",
    duplicateGoalName: "semantic",
    unboundEffectVariable: "semantic",
    duplicateSchemaSignature: "semantic",
    unusedParameter: "semantic",
    unbindableParameter: "semantic",
    unboundNumericVariable: "semantic",
    limitKeyNotInPattern: "semantic",
    limitVariableShared: "semantic",
  };
  const kinds = Object.keys(phases) as LoadErrorKind[];
  assert.equal(kinds.length, 28);
  assert.equal(kinds.filter((kind) => phases[kind] === "semantic").length, 9);
  for (const kind of kinds) assert.equal(loadError(kind, 1, 1, "m").phase, phases[kind], kind);
});

test("load-limits/limits load in clause order with their count, key, and patterns", () => {
  const document = loaded(
    "limit 1 per ?item in(?item, ?room), holding(?item).\na.\nlimit 2 holding(?item).",
  );
  assert.equal(document.state.size, 1);
  assert.deepEqual(document.schemas.limits.length, 2);
  const [first, second] = document.schemas.limits;
  assert.ok(
    first.equals(
      Limit.of(1, [v("item")], [fact("in", v("item"), v("room")), fact("holding", v("item"))]),
    ),
  );
  assert.ok(second.equals(Limit.of(2, [], [fact("holding", v("item"))])));
});

test("load-limits/the key is a set, in the first pattern's order", () => {
  assert.deepEqual(limitsOf("limit 1 per ?y, ?x, ?y t(?x, ?y)."), ["limit 1 per ?x, ?y t(?x, ?y)"]);
});

test("load-limits/the count is judged by form and value", () => {
  assert.equal(loaded("limit 007 a.").schemas.limits[0].count, 7);
  assert.equal(loaded("limit 2147483647 a.").schemas.limits[0].count, Limit.MAX_COUNT);
  for (const count of ["0", "-0", "-1", "1.0", "1E0", "1.5", "2147483648"]) {
    assert.deepEqual(syntaxError(`limit ${count} a.`), ["invalidLimit", 1, 7], count);
  }
  assert.deepEqual(syntaxError("limit 99999999999999999999 a."), ["integerOutOfRange", 1, 7]);
});

test("load-limits/each place in a clause rejects what the syntax table rejects", () => {
  const cases: Array<[string, LoadErrorKind, number]> = [
    ["limit a.", "unexpectedToken", 7],
    ["limit true.", "unexpectedToken", 7],
    ["limit", "unexpectedEndOfText", 6],
    ["limit 1.", "unexpectedToken", 8],
    ["limit 1 per.", "unexpectedToken", 12],
    ["limit 1 per a(?x).", "unexpectedToken", 13],
    ["limit 1 per ?a, a(?a).", "unexpectedToken", 17],
    ["limit 1 per ?a.", "unexpectedToken", 15],
    ["limit 1 per ?a ?b a(?a, ?b).", "unexpectedToken", 16],
    ["limit 1 per ?a per a(?a).", "reservedWord", 16],
    ["limit 1 cost a.", "reservedWord", 9],
    ["limit 1 ?x.", "unexpectedToken", 9],
    ["limit 1 a b.", "unexpectedToken", 11],
    ["limit 1 a, .", "unexpectedToken", 12],
    ["limit 1 a", "unexpectedEndOfText", 10],
    ["limit 1 per ?a a(?a), ; .", "unexpectedCharacter", 23],
    ["per.", "reservedWord", 1],
    ["limit(a).", "unexpectedToken", 6],
    ["price(apples, per).", "reservedWord", 15],
    ["?- at(?limit).", "reservedWord", 7],
  ];
  for (const [text, kind, column] of cases) {
    assert.deepEqual(syntaxError(text), [kind, 1, column], text);
  }
});

test("load-limits/registration errors are at the word limit, collected with the others", () => {
  assert.deepEqual(
    semanticErrors(
      "  limit 1 per ?x a(?x), b.\nlimit 1 c(?y), d(?y).\noperator Go adds at(?where).",
    ),
    [
      ["limitKeyNotInPattern", 1, 3],
      ["limitVariableShared", 2, 1],
      ["unboundEffectVariable", 3, 10],
    ],
  );
});

test("load-limits/one limit's repeated findings of one kind are one error", () => {
  assert.deepEqual(semanticErrors("limit 1 per ?x, ?y a(?z), b(?z)."), [
    ["limitKeyNotInPattern", 1, 1],
    ["limitVariableShared", 1, 1],
  ]);
});

test("load-limits/a lost or reordered limit makes documents unequal", () => {
  const build = (counts: number[]): Document =>
    unwrap(
      Document.create(
        State.empty(),
        unwrap(
          SchemaSet.create(
            [],
            counts.map((count) => Limit.of(count, [], [fact("holding")])),
          ),
        ),
      ),
    );
  assert.ok(build([1, 2]).equals(build([1, 2])));
  assert.ok(!build([1, 2]).equals(build([1])));
  assert.ok(!build([1]).equals(build([1, 2])));
  assert.ok(!build([1, 2]).equals(build([2, 1])));
});

test("load-limits/limits are written between the facts and the operators", () => {
  const text =
    "at(robot, hall).\n\nlimit 1 at(robot, ?p).\nlimit 1 per ?i in(?i, ?p), holding(?i).\n\noperator Wait.\n";
  const document = loaded(text);
  const written = write(document);
  assert.ok(written.ok);
  assert.equal(written.value, text);
  assert.ok(loaded(written.value).equals(document));
});

test("load-limits/the first unwritable item is in the key before the patterns", () => {
  const schemas = unwrap(SchemaSet.create([], [Limit.of(1, [v("per")], [fact("cost", v("per"))])]));
  const written = write(unwrap(Document.create(State.empty(), schemas)));
  assert.ok(!written.ok);
  assert.equal(written.error.kind, "unwritableVariable");
  assert.equal(load("limit 1 per ?per a.").ok, false);
});
