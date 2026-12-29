// Loading goal clauses, and the error policies: the `domain-language` spec's "Goal clauses are
// queries", "Several goals must all be named", "Reserved words and reserved syntax are
// rejected", "Loading yields a document or errors", "The first syntax error stops loading",
// "Semantic errors are collected", and "Errors carry a kind and a position".

import { test } from "node:test";
import assert from "node:assert/strict";
import { load, RESERVED_WORDS } from "../../src/language/mod.ts";
import { type Fact, GroundFact } from "../../src/unification/mod.ts";
import { c, fact, unwrap, v } from "../helpers.ts";
import { loaded, semanticErrors, syntaxError } from "./helpers.ts";

function sameFacts(actual: ReadonlyArray<Fact>, expected: ReadonlyArray<Fact>): void {
  assert.equal(actual.length, expected.length);
  assert.ok(
    actual.every((f, i) => f.equals(expected[i])),
    `${actual.map(String)} is not ${expected.map(String)}`,
  );
}

// --- Goal clauses are queries -------------------------------------------------------------

test("load-goals/an anonymous goal", () => {
  const { goals } = loaded("?- hasFirewood.");
  assert.equal(goals.length, 1);
  assert.equal(goals[0].name, undefined);
  sameFacts(goals[0].goal.conditions, [fact("hasFirewood")]);
});

test("load-goals/a named goal with variables shares them across conditions", () => {
  const [goal] = loaded("home ?- at(agent, camp), log(?any).").goals;
  assert.equal(goal.name, "home");
  sameFacts(goal.goal.conditions, [fact("at", c("agent"), c("camp")), fact("log", v("any"))]);
});

test("load-goals/an empty goal", () => {
  const anonymous = loaded("?- .").goals;
  assert.equal(anonymous.length, 1);
  assert.equal(anonymous[0].goal.conditions.length, 0);
  const named = loaded("fed ?- .").goals;
  assert.equal(named[0].name, "fed");
  assert.equal(named[0].goal.conditions.length, 0);
});

test("load-goals/goals keep their written order", () => {
  const { goals } = loaded("warm ?- hasFirewood.\nhome ?- at(agent, camp).\nfed ?- .");
  assert.deepEqual(
    goals.map((g) => g.name),
    ["warm", "home", "fed"],
  );
});

test("load-goals/goal punctuation", () => {
  assert.deepEqual(syntaxError("?- hasAxe"), ["unexpectedEndOfText", 1, 10]);
  assert.deepEqual(syntaxError("?- hasAxe hasLog."), ["unexpectedToken", 1, 11]);
  assert.deepEqual(syntaxError("?- ,hasAxe."), ["unexpectedToken", 1, 4]);
  assert.deepEqual(syntaxError("?- hasAxe,."), ["unexpectedToken", 1, 11]);
  // A number begins a comparison, so the relation is what is missing.
  assert.deepEqual(syntaxError("?- 42."), ["unexpectedToken", 1, 6]);
  assert.deepEqual(syntaxError("?-"), ["unexpectedEndOfText", 1, 3]);
  assert.deepEqual(syntaxError("?- hasAxe()."), ["emptyArguments", 1, 11]);
  // An identifier not followed by `?-` starts a fact.
  assert.deepEqual(syntaxError("warm hasAxe."), ["unexpectedToken", 1, 6]);
});

// --- Several goals must all be named ------------------------------------------------------

test("load-goals/one anonymous goal loads", () => {
  assert.ok(load("mature(oak3).\n?- mature(?x).").ok);
});

test("load-goals/an unnamed goal among several is rejected at its query token", () => {
  assert.deepEqual(semanticErrors("warm ?- hasFirewood.\n?- hasAxe."), [["unnamedGoal", 2, 1]]);
  assert.deepEqual(semanticErrors("?- hasFirewood.\n  ?- hasAxe."), [
    ["unnamedGoal", 1, 1],
    ["unnamedGoal", 2, 3],
  ]);
});

test("load-goals/a repeated goal name is rejected at the later name", () => {
  assert.deepEqual(semanticErrors("warm ?- hasFirewood.\nwarm ?- hasAxe."), [
    ["duplicateGoalName", 2, 1],
  ]);
  assert.deepEqual(semanticErrors("warm ?- a.\nwarm ?- b.\n warm ?- c."), [
    ["duplicateGoalName", 2, 1],
    ["duplicateGoalName", 3, 2],
  ]);
});

test("load-goals/no goals is valid", () => {
  assert.equal(
    loaded("axeAvailable.\noperator GetAxe needs axeAvailable adds hasAxe.").goals.length,
    0,
  );
});

// --- Reserved words and reserved syntax are rejected --------------------------------------

test("load-goals/the reserved words are the design's nine", () => {
  assert.deepEqual(
    [...RESERVED_WORDS],
    ["operator", "cost", "needs", "adds", "drops", "limit", "per", "true", "false"],
  );
});

test("load-goals/a reserved word as a functor is rejected at the word", () => {
  assert.deepEqual(syntaxError("cost(axe, 5)."), ["reservedWord", 1, 1]);
  assert.deepEqual(syntaxError("true."), ["reservedWord", 1, 1]);
  assert.deepEqual(syntaxError("?- needs."), ["reservedWord", 1, 4]);
  assert.deepEqual(syntaxError("operator A adds drops(x)."), ["reservedWord", 1, 17]);
});

test("load-goals/a reserved word as a goal name or operator name is rejected", () => {
  assert.deepEqual(syntaxError("adds ?- x."), ["reservedWord", 1, 1]);
  assert.deepEqual(syntaxError("operator false."), ["reservedWord", 1, 10]);
});

test("load-goals/a reserved word as an argument is rejected unless true or false", () => {
  assert.deepEqual(syntaxError("label(item, cost)."), ["reservedWord", 1, 13]);
  assert.deepEqual(syntaxError("label(operator)."), ["reservedWord", 1, 7]);
  assert.ok(load("flag(true, false).").ok);
});

test("load-goals/a reserved word as a variable name is rejected at the question mark", () => {
  assert.deepEqual(syntaxError("?- at(?cost)."), ["reservedWord", 1, 7]);
  assert.deepEqual(syntaxError("operator A(?true) needs p(?true)."), ["reservedWord", 1, 12]);
  // Raised when the variable is read, not by the parser deciding it does not belong there.
  assert.deepEqual(syntaxError("mature(oak3 ?cost)."), ["reservedWord", 1, 13]);
  assert.deepEqual(syntaxError("mature(oak3 3rd)."), ["malformedNumber", 1, 13]);
});

test("load-goals/a reserved word as a quoted string is a string", () => {
  const document = loaded('label(item, "cost").');
  assert.ok(document.state.contains(unwrap(GroundFact.create("label", [c("item"), c("cost")]))));
});

test("load-goals/reserved words are case-sensitive", () => {
  const document = loaded("Cost(axe).\ncosts(axe).\noperator Operator.");
  assert.equal(document.state.size, 2);
  assert.equal(document.schemas.schemas[0].name, "Operator");
});

test("load-goals/rule syntax is rejected at the colon", () => {
  assert.deepEqual(syntaxError("canChop(?t) :- mature(?t), hasAxe."), ["rulesNotSupported", 1, 13]);
  // Inside a string or a comment it means nothing.
  assert.ok(load('note(":-"). // :-').ok);
});

test("load-goals/a clause starting with a section word is reserved", () => {
  assert.deepEqual(syntaxError("needs x."), ["reservedWord", 1, 1]);
});

// --- The first syntax error stops loading -------------------------------------------------

test("load-goals/of two syntax errors only the first is reported", () => {
  assert.deepEqual(syntaxError("axeAvailable.\nmature(oak3 birch7).\nready.\nhasAxe.\n;\n"), [
    "unexpectedToken",
    2,
    13,
  ]);
});

test("load-goals/a syntax error hides semantic errors", () => {
  assert.deepEqual(
    syntaxError(
      "operator Careless(?tree) needs mature(?tree) adds marked(?stray).\n?- a.\n?- b.\nmature(oak3).\n\n\n\n\n?- hasAxe().",
    ),
    ["emptyArguments", 9, 11],
  );
});

// --- Semantic errors are collected --------------------------------------------------------

test("load-goals/several semantic errors are reported together and sorted", () => {
  assert.deepEqual(
    semanticErrors(
      "?- hasFirewood.\nnamed ?- hasAxe.\noperator Careless(?tree, ?spare)\n    needs mature(?tree)\n    adds marked(?stray).\noperator Careless(?a, ?b) needs p(?a, ?b).\nnamed ?- ready.\n",
    ),
    [
      ["unnamedGoal", 1, 1],
      ["unbindableParameter", 3, 10],
      ["unboundEffectVariable", 3, 10],
      ["unusedParameter", 3, 10],
      ["duplicateSchemaSignature", 6, 10],
      ["duplicateGoalName", 7, 1],
    ],
  );
});

test("load-goals/an unbound effect variable is reported once at the operator name", () => {
  assert.deepEqual(
    semanticErrors(
      "operator Careless(?tree)\n    needs mature(?tree)\n    adds marked(?stray), marked(?other).",
    ),
    [["unboundEffectVariable", 1, 10]],
  );
});

test("load-goals/a duplicate signature is reported at each later clause", () => {
  assert.deepEqual(semanticErrors("operator Wait.\noperator Wait.\noperator Wait."), [
    ["duplicateSchemaSignature", 2, 10],
    ["duplicateSchemaSignature", 3, 10],
  ]);
  // The same name with a different parameter count is a legal overload.
  assert.ok(
    load("operator Chop(?t) needs mature(?t) adds log(?t).\noperator Chop needs a adds b.").ok,
  );
});

test("load-goals/an unused parameter is also unbindable", () => {
  assert.deepEqual(semanticErrors("operator Idle(?unused)\n    adds idle."), [
    ["unbindableParameter", 1, 10],
    ["unusedParameter", 1, 10],
  ]);
});

test("load-goals/a delete-only parameter is unbindable", () => {
  assert.deepEqual(
    semanticErrors(
      "operator Clean(?spot, ?dirt)\n    needs at(agent, ?spot)\n    adds clean(?spot)\n    drops dirty(?dirt).",
    ),
    [["unbindableParameter", 1, 10]],
  );
});

test("load-goals/semantic errors carry the semantic phase", () => {
  const result = load("?- a.\n?- b.");
  assert.ok(!result.ok);
  assert.equal(result.error.phase, "semantic");
  assert.ok(result.error.errors.every((e) => e.phase === "semantic"));
  assert.match(String(result.error), /^semantic errors: unnamedGoal at 1:1/);
});

// --- Errors carry a kind and a position ---------------------------------------------------

test("load-goals/a column after a non-BMP character counts it as one", () => {
  assert.deepEqual(syntaxError('label(tree, "🌲") x.'), ["unexpectedToken", 1, 18]);
});

test("load-goals/a text with carriage-return line-feed endings reports the third line", () => {
  assert.deepEqual(syntaxError("a.\r\nb.\r\nc(;"), ["unexpectedCharacter", 3, 3]);
});

// --- Loading yields a document or errors --------------------------------------------------

test("load-goals/loading returns frozen values", () => {
  const result = load("mature(oak3).\n?- mature(?x).");
  assert.ok(result.ok);
  assert.ok(Object.isFrozen(result));
  assert.ok(Object.isFrozen(result.value));
  assert.ok(Object.isFrozen(result.value.goals));
  const failure = load("?- a.\n?- b.");
  assert.ok(!failure.ok);
  assert.ok(Object.isFrozen(failure) && Object.isFrozen(failure.error.errors));
});
