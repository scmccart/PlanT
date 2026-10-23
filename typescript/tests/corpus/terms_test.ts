import assert from "node:assert/strict";
import { Constant, Fact, type Term, Variable } from "../../src/unification/mod.ts";
import type { TermParseError } from "./error.ts";
import { parseFact, parseGroundFact } from "./terms.ts";

function v(name: string): Term {
  const made = Variable.create(name);
  assert.ok(made.ok);
  return made.value;
}

function s(value: string): Term {
  const made = Constant.string(value);
  assert.ok(made.ok);
  return made.value;
}

function d(value: number): Term {
  const made = Constant.double(value);
  assert.ok(made.ok);
  return made.value;
}

function fact(functor: string, args: Term[]): Fact {
  const made = Fact.create(functor, args);
  assert.ok(made.ok);
  return made.value;
}

function parsed(input: string): Fact {
  const r = parseFact(input);
  assert.ok(r.ok, r.ok ? "" : String(r.error));
  return r.value;
}

function failure(input: string): TermParseError {
  const r = parseFact(input);
  assert.ok(!r.ok, `expected '${input}' to be rejected`);
  return r.error;
}

Deno.test("terms/constant shapes type themselves lexically", () => {
  assert.ok(parsed("f(abc)").equals(fact("f", [s("abc")])));
  assert.ok(parsed("f(42)").equals(fact("f", [Constant.long(42n)])));
  assert.ok(parsed("f(4.5)").equals(fact("f", [d(4.5)])));
  assert.ok(parsed("f(true)").equals(fact("f", [Constant.bool(true)])));
  assert.ok(parsed("f(false)").equals(fact("f", [Constant.bool(false)])));
  assert.ok(parsed("cost(-3)").equals(fact("cost", [Constant.long(-3n)])));
  assert.ok(parsed("cost(-4.5)").equals(fact("cost", [d(-4.5)])));
  assert.ok(parsed("at(agent, camp)").equals(fact("at", [s("agent"), s("camp")])));
});

Deno.test("terms/true1 and Truex are strings, not bools", () => {
  assert.ok(parsed("f(true1)").equals(fact("f", [s("true1")])));
  assert.ok(parsed("f(True)").equals(fact("f", [s("True")])));
});

Deno.test("terms/variables", () => {
  assert.ok(parsed("mature(?tree)").equals(fact("mature", [v("tree")])));
  assert.ok(parsed("owns(?who, axe)").equals(fact("owns", [v("who"), s("axe")])));
});

Deno.test("terms/bare zero-arity functor is a zero-argument fact", () => {
  assert.ok(parsed("axeAvailable").equals(fact("axeAvailable", [])));
});

Deno.test("terms/empty parens are rejected at the close paren", () => {
  const e = failure("hasAxe()");
  assert.equal(e.input, "hasAxe()");
  assert.equal(e.position, 7);
});

Deno.test("terms/nested compounds are rejected at the inner paren, naming flatness", () => {
  const e = failure("f(g(x))");
  assert.equal(e.input, "f(g(x))");
  assert.equal(e.position, 3);
  assert.match(e.expected.toLowerCase(), /flat/);
});

Deno.test("terms/whitespace is tolerated around arguments, commas and parentheses", () => {
  assert.ok(parsed("at( agent , camp )").equals(fact("at", [s("agent"), s("camp")])));
  assert.ok(parsed("  at(agent,camp)  ").equals(fact("at", [s("agent"), s("camp")])));
});

Deno.test("terms/malformed input is rejected at the expected position", () => {
  const cases: Array<[string, number]> = [
    ["", 0],
    ["f(", 2],
    ["f(a,)", 4],
    ["f a", 2],
    ["?", 0],
    ["f(a) extra", 5],
    ["f(@)", 2],
    ["f(-)", 3],
    ["f(1.)", 4],
    ["f(a b)", 4],
    ["1f", 0],
    ["f(?)", 3],
  ];
  for (const [input, position] of cases) {
    const e = failure(input);
    assert.equal(e.input, input);
    assert.equal(e.position, position, `position for ${JSON.stringify(input)}`);
  }
});

Deno.test("terms/error text names the input and position", () => {
  assert.equal(
    failure("f(a,)").toString(),
    "cannot parse term 'f(a,)' at position 4: expected a variable or constant.",
  );
});

Deno.test("terms/integers are 64-bit: the bounds parse exactly, beyond them is a lexical error", () => {
  assert.ok(
    parsed("f(9223372036854775807)").equals(fact("f", [Constant.long(9223372036854775807n)])),
  );
  assert.ok(
    parsed("f(-9223372036854775808)").equals(fact("f", [Constant.long(-9223372036854775808n)])),
  );
  for (const literal of ["9223372036854775808", "-9223372036854775809"]) {
    const e = failure(`f(${literal})`);
    assert.equal(e.position, 2);
    assert.ok(e.expected.includes(literal), e.expected);
  }
});

Deno.test("terms/integers keep full precision beyond Number.MAX_SAFE_INTEGER", () => {
  const f = parsed("f(9007199254740993)");
  assert.ok(f.equals(fact("f", [Constant.long(9007199254740993n)])));
});

Deno.test("terms/a decimal that overflows to infinity is rejected, not accepted as non-finite", () => {
  const e = failure(`f(1${"0".repeat(400)}.0)`);
  assert.equal(e.position, 2);
  assert.match(e.expected, /finite/);
});

Deno.test("terms/negative zero decimal is the same constant as zero", () => {
  assert.ok(parsed("f(-0.0)").equals(parsed("f(0.0)")));
});

Deno.test("terms/positions count code points, not UTF-16 units", () => {
  // "f(<astral> @)": the astral letter is one code point (two UTF-16 units), so '@' is at 4.
  const e = failure("f(\u{1D41A} @)");
  assert.equal(e.position, 4);
  assert.ok(parsed("f(\u{1D41A}b)").equals(fact("f", [s("\u{1D41A}b")])));
});

Deno.test("terms/parseGroundFact accepts constants and zero-arity facts", () => {
  const g = parseGroundFact("at(agent, camp)");
  assert.ok(g.ok);
  assert.equal(g.value.functor, "at");
  assert.equal(g.value.args.length, 2);
  const bare = parseGroundFact("axeAvailable");
  assert.ok(bare.ok);
  assert.equal(bare.value.arity, 0);
});

Deno.test("terms/parseGroundFact rejects a variable at its position, naming it", () => {
  const r = parseGroundFact("mature(?tree)");
  assert.ok(!r.ok);
  assert.equal(r.error.input, "mature(?tree)");
  assert.equal(r.error.position, 7);
  assert.ok(r.error.expected.includes("?tree"));
  const second = parseGroundFact("at(camp, ?to)");
  assert.ok(!second.ok);
  assert.equal(second.error.position, 9);
});

Deno.test("terms/parseGroundFact propagates lexical errors", () => {
  const r = parseGroundFact("f(g(x))");
  assert.ok(!r.ok);
  assert.equal(r.error.position, 3);
});
