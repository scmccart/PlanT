// Loading operator clauses: the `domain-language` spec's "Operator clauses define operator
// schemas" and "Operator costs are static numbers".

import { test } from "node:test";
import assert from "node:assert/strict";
import type { OperatorSchema } from "../../src/planner/mod.ts";
import { plainAdds } from "../../src/planner/schema.ts";
import { Constant, type Fact, type Term } from "../../src/unification/mod.ts";
import { c, fact, unwrap, v } from "../helpers.ts";
import { loaded, syntaxError } from "./helpers.ts";

/** The only operator schema in `text`. */
function onlySchema(text: string): OperatorSchema {
  const schemas = loaded(text).schemas.schemas;
  assert.equal(schemas.length, 1, JSON.stringify(text));
  return schemas[0];
}

function staticCost(schema: OperatorSchema): number {
  if (schema.cost.kind !== "static") assert.fail("a loaded operator has a host-computed cost");
  return schema.cost.cost.value;
}

function sameFacts(actual: ReadonlyArray<Fact>, expected: ReadonlyArray<Fact>): void {
  assert.deepEqual(actual.map(String), expected.map(String));
  assert.ok(actual.every((f, i) => f.equals(expected[i])));
}

const FULL =
  "operator ChopLog(?tree) cost 4 needs mature(?tree), hasAxe adds log(?tree), felled(?tree) drops mature(?tree).";

// --- Operator clauses define operator schemas ---------------------------------------------

test("load-operators/a full operator", () => {
  const schema = onlySchema(FULL);
  assert.equal(schema.name, "ChopLog");
  assert.equal(schema.parameters.length, 1);
  assert.ok(schema.parameters[0].equals(v("tree")));
  assert.equal(staticCost(schema), 4);
  sameFacts(schema.preconditions, [fact("mature", v("tree")), fact("hasAxe")]);
  sameFacts(plainAdds(schema), [fact("log", v("tree")), fact("felled", v("tree"))]);
  sameFacts(schema.deleteList, [fact("mature", v("tree"))]);
});

test("load-operators/an operator without parameters or sections", () => {
  const schema = onlySchema("operator Wait.");
  assert.equal(schema.name, "Wait");
  assert.equal(schema.parameters.length, 0);
  assert.equal(schema.preconditions.length, 0);
  assert.equal(schema.addList.length, 0);
  assert.equal(schema.deleteList.length, 0);
  assert.equal(staticCost(schema), 1);
});

test("load-operators/sections in another order load to the same schema", () => {
  const reordered = onlySchema(
    "operator ChopLog(?tree) drops mature(?tree) adds log(?tree), felled(?tree) needs mature(?tree), hasAxe cost 4.",
  );
  const conventional = onlySchema(FULL);
  assert.ok(reordered.equals(conventional));
  assert.equal(staticCost(reordered), staticCost(conventional));
});

test("load-operators/a repeated section is rejected at the second word", () => {
  assert.deepEqual(
    syntaxError(
      "operator ChopLog(?tree)\n    needs mature(?tree)\n    adds log(?tree)\n    needs hasAxe.",
    ),
    ["duplicateSection", 4, 5],
  );
  // Raised when the word is read, before its contents are parsed.
  assert.deepEqual(syntaxError("operator A cost 1 cost ;"), ["duplicateSection", 1, 19]);
});

test("load-operators/a parameter that is not a variable is rejected at that token", () => {
  assert.deepEqual(syntaxError("operator Chop(oak3)."), ["parameterNotVariable", 1, 15]);
  assert.deepEqual(syntaxError("operator Chop(?x, 4)."), ["parameterNotVariable", 1, 19]);
  assert.deepEqual(syntaxError('operator Chop("oak3").'), ["parameterNotVariable", 1, 15]);
  assert.deepEqual(syntaxError("operator Chop(true)."), ["parameterNotVariable", 1, 15]);
  assert.deepEqual(syntaxError("operator Chop(cost)."), ["parameterNotVariable", 1, 15]);
  assert.deepEqual(syntaxError("operator Chop(2.5)."), ["parameterNotVariable", 1, 15]);
});

test("load-operators/parameter list punctuation", () => {
  assert.deepEqual(syntaxError("operator Chop()."), ["emptyArguments", 1, 15]);
  assert.deepEqual(syntaxError("operator Chop(?x ?y)."), ["unexpectedToken", 1, 18]);
  assert.deepEqual(syntaxError("operator Chop(?x,)."), ["unexpectedToken", 1, 18]);
  assert.deepEqual(syntaxError("operator Chop(?x)(?y)."), ["unexpectedToken", 1, 18]);
  assert.deepEqual(syntaxError("operator Chop(?x"), ["unexpectedEndOfText", 1, 17]);
});

test("load-operators/operator names and section terms follow the identifier rules", () => {
  assert.deepEqual(syntaxError("operator cost."), ["reservedWord", 1, 10]);
  assert.deepEqual(syntaxError("operator ?x."), ["unexpectedToken", 1, 10]);
  assert.deepEqual(syntaxError("operator"), ["unexpectedEndOfText", 1, 9]);
  assert.deepEqual(syntaxError("operator Chop needs cost."), ["reservedWord", 1, 21]);
  assert.deepEqual(syntaxError("operator Chop needs ."), ["unexpectedToken", 1, 21]);
  assert.deepEqual(syntaxError("operator Chop adds a,."), ["unexpectedToken", 1, 22]);
  assert.deepEqual(syntaxError("operator Chop rested."), ["unexpectedToken", 1, 15]);
  assert.deepEqual(syntaxError("operator Chop adds rested"), ["unexpectedEndOfText", 1, 26]);
});

test("load-operators/no declarations are needed", () => {
  // `sharp` appears once, in one operator's `needs`, and nowhere else.
  sameFacts(onlySchema("operator Chop needs sharp adds chopped.").preconditions, [fact("sharp")]);
});

test("load-operators/constants and variables mix in section terms", () => {
  const schema = onlySchema(
    'operator Walk(?to) needs at(agent, "camp", 3, 2.5, true) adds at(agent, ?to).',
  );
  const expected: Term[] = [
    c("agent"),
    c("camp"),
    Constant.long(3n),
    unwrap(Constant.double(2.5)),
    Constant.bool(true),
  ];
  assert.ok(fact("at", ...expected).equals(schema.preconditions[0]));
});

test("load-operators/a repeated parameter is accepted as the API accepts it", () => {
  // The language adds no rule: `OperatorSchema.create` and `SchemaSet.create` accept it.
  const schema = onlySchema("operator Pair(?x, ?x) needs p(?x) adds q(?x).");
  assert.deepEqual(schema.parameters.map(String), ["?x", "?x"]);
});

// --- Operator costs are static numbers ----------------------------------------------------

test("load-operators/the default cost is one", () => {
  assert.equal(staticCost(onlySchema("operator Rest adds rested.")), 1);
});

test("load-operators/a fractional cost", () => {
  assert.equal(staticCost(onlySchema("operator Rest cost 2.5 adds rested.")), 2.5);
});

test("load-operators/a cost before the terminating period", () => {
  const schemas = loaded("operator Chop cost 4.operator Split cost 3.5.").schemas.schemas;
  assert.equal(schemas.length, 2);
  assert.equal(staticCost(schemas[0]), 4);
  assert.equal(staticCost(schemas[1]), 3.5);
});

test("load-operators/an integer cost becomes the double of the same value", () => {
  assert.equal(staticCost(onlySchema("operator Rest cost 7.")), 7);
  // The integer 1E17 and the double 1E+17 are the same cost.
  assert.equal(staticCost(onlySchema("operator Rest cost 100000000000000000.")), 1e17);
  assert.equal(staticCost(onlySchema("operator Rest cost 1E+17.")), 1e17);
  // Beyond 2^53 an integer cost becomes the nearest double.
  assert.equal(staticCost(onlySchema("operator Rest cost 9007199254740993.")), 9007199254740992);
});

test("load-operators/a negative cost is rejected at the literal", () => {
  assert.deepEqual(syntaxError("operator Chop cost -1."), ["invalidCost", 1, 20]);
  assert.deepEqual(syntaxError("operator Chop cost -0.5."), ["invalidCost", 1, 20]);
  assert.deepEqual(syntaxError("operator Chop cost -1E-300."), ["invalidCost", 1, 20]);
});

test("load-operators/a cost is judged by value, so every zero is a cost of 0", () => {
  for (const text of [
    "operator Rest cost -0.",
    "operator Rest cost -0.0.",
    "operator Rest cost -1E-400.",
    "operator Rest cost 0E5.",
  ]) {
    const cost = staticCost(onlySchema(text));
    assert.ok(Object.is(cost, 0), `${JSON.stringify(text)} gave ${cost}`);
  }
});

test("load-operators/a cost must be a number", () => {
  assert.deepEqual(syntaxError("operator Chop cost x."), ["unexpectedToken", 1, 20]);
  assert.deepEqual(syntaxError('operator Chop cost "4".'), ["unexpectedToken", 1, 20]);
  assert.deepEqual(syntaxError("operator Chop cost"), ["unexpectedEndOfText", 1, 19]);
  assert.deepEqual(syntaxError("operator Chop cost 1E309."), ["numberOutOfRange", 1, 20]);
  assert.deepEqual(syntaxError("operator Chop cost 99999999999999999999."), [
    "integerOutOfRange",
    1,
    20,
  ]);
});
