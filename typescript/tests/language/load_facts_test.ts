// Loading fact clauses and terms: the `domain-language` spec's "A file is a sequence of clauses",
// "Terms are flat and constants type themselves by shape", "Identifiers are ASCII", "Quoted
// strings write any string constant", and "Fact clauses form the initial state".

import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/mod.ts";
import { load } from "../../src/language/mod.ts";
import { type Constant, Constant as C, GroundFact } from "../../src/unification/mod.ts";
import { unwrap } from "../helpers.ts";
import { loaded, syntaxError } from "./helpers.ts";

const str = (value: string): Constant => unwrap(C.string(value));
const double = (value: number): Constant => unwrap(C.double(value));
const ground = (functor: string, ...args: Constant[]): GroundFact =>
  unwrap(GroundFact.create(functor, args));
const state = (...facts: GroundFact[]): State => State.fromFacts(facts);

/** The arguments of the one fact in `text`. */
function onlyFactArgs(text: string): ReadonlyArray<Constant> {
  const facts = [...loaded(text).state.facts()];
  assert.equal(facts.length, 1, JSON.stringify(text));
  return facts[0].args;
}

function sameConstants(actual: ReadonlyArray<Constant>, expected: ReadonlyArray<Constant>): void {
  assert.equal(actual.length, expected.length);
  actual.forEach((c, i) => {
    assert.ok(c.equals(expected[i]), `argument ${i}: ${c} (${c.kind}) is not ${expected[i]}`);
  });
}

// --- A file is a sequence of clauses ------------------------------------------------------

test("load-facts/mixed clauses load in any order", () => {
  const document = loaded(
    "?- hasFirewood.\nmature(oak3).\noperator Chop needs hasAxe adds hasFirewood.\naxeAvailable.\n",
  );
  assert.ok(document.state.equals(state(ground("mature", str("oak3")), ground("axeAvailable"))));
  assert.equal(document.schemas.schemas.length, 1);
  assert.equal(document.goals.length, 1);
});

test("load-facts/an empty text or only whitespace and comments is the empty document", () => {
  for (const text of ["", "  \n\t\r\n", "// a comment\n\n// another, no line feed"]) {
    const document = loaded(text);
    assert.equal(document.state.size, 0, JSON.stringify(text));
    assert.equal(document.schemas.schemas.length, 0, JSON.stringify(text));
    assert.equal(document.goals.length, 0, JSON.stringify(text));
  }
});

test("load-facts/layout is free", () => {
  const oneLine = "operator ChopLog(?tree) cost 4 needs mature(?tree), hasAxe adds log(?tree).";
  const spread =
    "operator // keyword\nChopLog\n( ?tree ) // parameters\ncost\t4\nneeds mature (\n?tree\n) ,hasAxe\nadds log(?tree)\n.";
  assert.ok(loaded(oneLine).equals(loaded(spread)));
});

test("load-facts/a missing period is an error where the period was expected", () => {
  assert.deepEqual(syntaxError("mature(oak3)\naxeAvailable."), ["unexpectedToken", 2, 1]);
  assert.deepEqual(syntaxError("mature(oak3).\naxeAvailable\n"), ["unexpectedEndOfText", 3, 1]);
  assert.deepEqual(syntaxError("hasAxe"), ["unexpectedEndOfText", 1, 7]);
});

// --- Terms are flat and constants type themselves by shape --------------------------------

test("load-facts/constant kinds", () => {
  sameConstants(onlyFactArgs("reading(sensor1, 42, 4.5, true)."), [
    str("sensor1"),
    C.long(42n),
    double(4.5),
    C.bool(true),
  ]);
  sameConstants(onlyFactArgs("flag(false)."), [C.bool(false)]);
});

test("load-facts/negative and exponent numbers", () => {
  sameConstants(onlyFactArgs("offset(-3, -4.5, 1E+17)."), [
    C.long(-3n),
    double(-4.5),
    double(1e17),
  ]);
});

test("load-facts/an integer is a bigint constant, exact beyond 2^53", () => {
  const [arg] = onlyFactArgs("big(9007199254740993).");
  assert.equal(arg.kind, "long");
  assert.equal(arg.value, 9007199254740993n);
});

test("load-facts/an integer and an integral double are different constants", () => {
  const document = loaded("weight(log, 4.0).\nweight(log, 4).\n");
  assert.equal(document.state.size, 2);
  assert.ok(document.state.contains(ground("weight", str("log"), double(4))));
  assert.ok(document.state.contains(ground("weight", str("log"), C.long(4n))));
});

test("load-facts/negative zero is the double zero, and -0 is the integer zero", () => {
  sameConstants(onlyFactArgs("level(-0.0)."), [double(0)]);
  assert.ok(Object.is(onlyFactArgs("level(-0.0).")[0].value, 0));
  sameConstants(onlyFactArgs("level(-0)."), [C.long(0n)]);
});

test("load-facts/a zero-argument term is a bare functor", () => {
  assert.equal(onlyFactArgs("axeAvailable.").length, 0);
});

test("load-facts/empty parentheses are rejected at the closing parenthesis", () => {
  assert.deepEqual(syntaxError("hasAxe()."), ["emptyArguments", 1, 8]);
});

test("load-facts/a nested term is rejected at its opening parenthesis", () => {
  assert.deepEqual(syntaxError("f(g(x))."), ["nestedTerm", 1, 4]);
  assert.deepEqual(syntaxError("holds(agent, item(axe))."), ["nestedTerm", 1, 18]);
  assert.deepEqual(syntaxError("f(1(x))."), ["nestedTerm", 1, 4]);
});

test("load-facts/an integer out of range is rejected at the literal", () => {
  assert.deepEqual(syntaxError("count(logs, 9223372036854775808)."), ["integerOutOfRange", 1, 13]);
});

test("load-facts/argument lists need commas and a closing parenthesis", () => {
  assert.deepEqual(syntaxError("mature(oak3 birch7)."), ["unexpectedToken", 1, 13]);
  assert.deepEqual(syntaxError("at(agent,)."), ["unexpectedToken", 1, 10]);
  assert.deepEqual(syntaxError("at(,agent)."), ["unexpectedToken", 1, 4]);
  assert.deepEqual(syntaxError("at(agent"), ["unexpectedEndOfText", 1, 9]);
});

// --- Identifiers are ASCII ----------------------------------------------------------------

test("load-facts/an underscore in a name", () => {
  assert.ok(loaded("fire_wood(log_1).").state.equals(state(ground("fire_wood", str("log_1")))));
});

test("load-facts/a non-ASCII letter in a name is rejected at that character", () => {
  assert.deepEqual(syntaxError("café(open)."), ["unexpectedCharacter", 1, 4]);
  assert.deepEqual(syntaxError("at(agent, lobbyé)."), ["unexpectedCharacter", 1, 16]);
});

// --- Quoted strings write any string constant ---------------------------------------------

test("load-facts/a string that looks like a number", () => {
  sameConstants(onlyFactArgs('code(vault, "0042").'), [str("vault"), str("0042")]);
});

test("load-facts/a string with a space", () => {
  sameConstants(onlyFactArgs('name(guard, "Old Tom").'), [str("guard"), str("Old Tom")]);
});

test("load-facts/quoted and bare forms agree", () => {
  const document = loaded('at(guard, lobby).\nat(guard, "lobby").\nat("guard", "lobby").');
  assert.ok(document.state.equals(state(ground("at", str("guard"), str("lobby")))));
});

test("load-facts/escapes", () => {
  sameConstants(onlyFactArgs('said(guard, "say \\"hi\\" \\\\ bye").'), [
    str("guard"),
    str('say "hi" \\ bye'),
  ]);
});

test("load-facts/a line feed escape in a string", () => {
  sameConstants(onlyFactArgs('note(sign, "Keep out.\\nNo chopping.").'), [
    str("sign"),
    str("Keep out.\nNo chopping."),
  ]);
});

test("load-facts/a line break inside a string is rejected at its opening quote", () => {
  assert.deepEqual(syntaxError('note(sign, "Keep out.\nNo chopping.").'), [
    "unterminatedString",
    1,
    12,
  ]);
});

test("load-facts/an unterminated string is rejected at its opening quote", () => {
  assert.deepEqual(syntaxError('axeAvailable.\nlabel(guard, "Old Tom).\nready.\n'), [
    "unterminatedString",
    2,
    14,
  ]);
});

test("load-facts/an unknown escape is rejected at the backslash", () => {
  assert.deepEqual(syntaxError('note(sign, "Keep out\\tNo chopping").'), ["invalidEscape", 1, 21]);
});

test("load-facts/a blank string is rejected at its opening quote", () => {
  assert.deepEqual(syntaxError('name(guard, " \t ").'), ["blankString", 1, 13]);
  assert.deepEqual(syntaxError('name(guard, "").'), ["blankString", 1, 13]);
  assert.deepEqual(syntaxError('name(guard, "\\n").'), ["blankString", 1, 13]);
});

// --- Fact clauses form the initial state --------------------------------------------------

test("load-facts/facts become the state", () => {
  const document = loaded("mature(oak3).\naxeAvailable.");
  assert.ok(document.state.equals(state(ground("mature", str("oak3")), ground("axeAvailable"))));
});

test("load-facts/a variable in a fact is rejected at the variable", () => {
  assert.deepEqual(syntaxError("mature(?tree)."), ["nonGroundFact", 1, 8]);
  // The first variable is reported.
  assert.deepEqual(syntaxError("at(a, ?x, ?y)."), ["nonGroundFact", 1, 7]);
});

test("load-facts/a clause is known to be a fact only at its period", () => {
  // An error before the period wins over the variable.
  assert.deepEqual(syntaxError("mature(?tree) ;"), ["unexpectedCharacter", 1, 15]);
  assert.deepEqual(syntaxError("mature(?tree)"), ["unexpectedEndOfText", 1, 14]);
  assert.deepEqual(syntaxError("canChop(?t) :- hasAxe."), ["rulesNotSupported", 1, 13]);
  // The non-ground fact is reported at its period, before the next clause is lexed.
  assert.deepEqual(syntaxError("mature(?tree). ;"), ["nonGroundFact", 1, 8]);
});

test("load-facts/a repeated fact is not an error", () => {
  assert.ok(
    loaded("mature(oak3).\nmature(oak3).").state.equals(state(ground("mature", str("oak3")))),
  );
});

test("load-facts/a clause cannot start with punctuation or a constant", () => {
  assert.deepEqual(syntaxError("(a)."), ["unexpectedToken", 1, 1]);
  assert.deepEqual(syntaxError("42."), ["unexpectedToken", 1, 1]);
  assert.deepEqual(syntaxError('"a".'), ["unexpectedToken", 1, 1]);
  assert.deepEqual(syntaxError("?x."), ["unexpectedToken", 1, 1]);
  assert.deepEqual(syntaxError("."), ["unexpectedToken", 1, 1]);
});

test("load-facts/a load error carries its phase and a message, and the failure is iterable", () => {
  const result = load("mature(?tree).");
  assert.ok(!result.ok);
  const [error] = result.error;
  assert.equal(error.phase, "syntax");
  assert.match(error.message, /\?tree/);
  assert.equal(String(error), `nonGroundFact at 1:8: ${error.message}`);
  assert.match(String(result.error), /^syntax error: nonGroundFact at 1:8/);
});
