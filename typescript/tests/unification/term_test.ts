import { test } from "node:test";
import assert from "node:assert/strict";
import {
  Constant,
  type Constant as ConstantType,
  isBlank,
  isConstant,
  isVariable,
  keyOf,
  mintVariable,
  type Term,
  type TermError,
  Variable,
  type StringConstant,
  type DoubleConstant,
} from "../../src/unification/term.ts";
import { Fact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";

function unwrap<T>(r: Result<T, TermError>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const str = (s: string): StringConstant => unwrap(Constant.string(s));
const dbl = (d: number): DoubleConstant => unwrap(Constant.double(d));
const variable = (n: string): Variable => unwrap(Variable.create(n));

function unwrapErr<T>(r: Result<T, TermError>): TermError {
  if (r.ok) throw new Error("expected err");
  return r.error;
}

test("string constants: structural equality", () => {
  assert.ok(str("oak3").equals(str("oak3")));
  assert.ok(!str("oak3").equals(str("birch7")));
  assert.equal(keyOf(str("oak3")), keyOf(str("oak3")));
});

test("long, double, bool constants: same value equal", () => {
  assert.ok(Constant.long(42n).equals(Constant.long(42n)));
  assert.ok(!Constant.long(42n).equals(Constant.long(43n)));
  assert.ok(dbl(4.5).equals(dbl(4.5)));
  assert.ok(Constant.bool(true).equals(Constant.bool(true)));
  assert.ok(!Constant.bool(true).equals(Constant.bool(false)));
});

test('long 1, double 1 and string "1" are pairwise unequal with distinct keys', () => {
  const all: ConstantType[] = [Constant.long(1n), dbl(1), str("1")];
  for (const [i, a] of all.entries()) {
    for (const [j, b] of all.entries()) {
      if (i !== j) {
        assert.ok(!a.equals(b), `${i} vs ${j}`);
        assert.notEqual(keyOf(a), keyOf(b));
      }
    }
  }
});

test('string "true" differs from bool true; strings that look like keys do not collide', () => {
  assert.ok(!str("true").equals(Constant.bool(true)));
  assert.ok(!str("1").equals(Constant.long(1n)));
  assert.notEqual(keyOf(str('"x"')), keyOf(str("x")));
});

test("long constants hold values beyond 2^53 exactly", () => {
  const a = Constant.long(9007199254740993n);
  const b = Constant.long(9007199254740992n);
  assert.ok(!a.equals(b));
  assert.equal(a.toString(), "9007199254740993");
});

test("double -0 is normalised to 0", () => {
  const negative = dbl(-0);
  assert.ok(negative.equals(dbl(0)));
  assert.equal(keyOf(negative), keyOf(dbl(0)));
  assert.ok(Object.is(negative.value, 0));
  assert.equal(negative.toString(), "0");
});

test("double rejects NaN and infinities, naming value and rule", () => {
  for (const [v, text] of [
    [NaN, "NaN"],
    [Infinity, "Infinity"],
    [-Infinity, "-Infinity"],
  ] as const) {
    const e = unwrapErr(Constant.double(v));
    assert.equal(e.kind, "nonFiniteDouble");
    assert.equal(e.message, `double constant must be finite, got ${text}`);
  }
});

test("empty and whitespace-only strings are rejected, naming value and rule", () => {
  for (const bad of ["", "   ", "\t\n"]) {
    const e = unwrapErr(Constant.string(bad));
    assert.equal(e.kind, "emptySymbol");
    assert.ok(e.message.includes("non-empty"));
    assert.ok(e.message.includes(JSON.stringify(bad)));
  }
});

test("TermError is a plain value, not an Error, and toString renders the message", () => {
  const e = unwrapErr(Constant.string(""));
  assert.ok(!(e instanceof Error));
  assert.equal(e.toString(), e.message);
  assert.ok(Object.isFrozen(e));
});

test("constant toString renders reference notation", () => {
  assert.equal(str("oak3").toString(), "oak3");
  assert.equal(Constant.long(42n).toString(), "42");
  assert.equal(dbl(4.5).toString(), "4.5");
  assert.equal(dbl(1.5e20).toString(), "1.5E+20");
  assert.equal(dbl(0.00001).toString(), "1E-05");
  assert.equal(Constant.bool(true).toString(), "true");
  assert.equal(Constant.bool(false).toString(), "false");
});

test("constant kind and value fields", () => {
  assert.equal(str("a").kind, "string");
  assert.equal(Constant.long(1n).kind, "long");
  assert.equal(dbl(1).kind, "double");
  assert.equal(Constant.bool(true).kind, "bool");
  assert.equal(Constant.long(7n).value, 7n);
});

test("public Variable.create always yields generation 0", () => {
  const v = variable("tree");
  assert.equal(v.generation, 0);
  assert.equal(v.name, "tree");
});

test("variable equality: name and generation", () => {
  assert.ok(variable("tree").equals(variable("tree")));
  assert.ok(!variable("tree").equals(variable("who")));
  const renamed = mintVariable("tree", 17);
  assert.ok(!variable("tree").equals(renamed));
  assert.ok(renamed.equals(mintVariable("tree", 17)));
  assert.equal(keyOf(renamed), keyOf(mintVariable("tree", 17)));
  assert.notEqual(keyOf(renamed), keyOf(variable("tree")));
});

test("empty or whitespace variable names are rejected", () => {
  for (const bad of ["", "   ", "\t\n ", "\u0085"]) {
    const e = unwrapErr(Variable.create(bad));
    assert.equal(e.kind, "emptySymbol");
    assert.ok(e.message.includes("non-empty"));
    assert.ok(e.message.includes(JSON.stringify(bad)));
  }
});

// Unicode White_Space (Rust str::trim, .NET IsWhiteSpace): U+0085 is whitespace, U+FEFF is not.
test("whitespace rule is Unicode White_Space for variables and strings", () => {
  for (const bad of ["\u0085", "\t\n ", "\u00a0\u2003"]) {
    assert.equal(unwrapErr(Variable.create(bad)).kind, "emptySymbol");
    assert.equal(unwrapErr(Constant.string(bad)).kind, "emptySymbol");
  }
  assert.equal(variable("\uFEFF").name, "\uFEFF");
  assert.equal(str("\uFEFF").value, "\uFEFF");
});

test("a variable name that begins with ? is rejected with its own kind", () => {
  for (const bad of ["?tree", "?", "??", "?a b", "?\u{1F332}"]) {
    const e = unwrapErr(Variable.create(bad));
    assert.equal(e.kind, "leadingVariableMarker", JSON.stringify(bad));
    assert.notEqual(e.kind, "emptySymbol");
    assert.ok(e.message.includes("'?'"));
    assert.ok(e.message.includes(JSON.stringify(bad)));
  }
});

test("a blank name is still emptySymbol, and a ? after the first code point is allowed", () => {
  assert.equal(unwrapErr(Variable.create(" ")).kind, "emptySymbol");
  assert.equal(unwrapErr(Variable.create("")).kind, "emptySymbol");
  // Only the first code point is the marker position; leading whitespace is not stripped.
  assert.equal(variable("is?done").name, "is?done");
  assert.equal(variable("is?done").toString(), "?is?done");
  assert.equal(variable(" ?x").name, " ?x");
  assert.equal(variable("tree").toString(), "?tree");
});

test("renamed copies are unaffected by the leading ? rule", () => {
  const renamed = mintVariable("tree", 3);
  assert.equal(renamed.name, "tree");
  assert.ok(!renamed.name.startsWith("?"));
  assert.equal(renamed.toString(), "?tree#3");
});

// `docs/designs/planner.md`, "Symbols": the fixed list of the 25 White_Space code points.
const WHITE_SPACE: ReadonlyArray<number> = [
  0x0009, 0x000a, 0x000b, 0x000c, 0x000d, 0x0020, 0x0085, 0x00a0, 0x1680, 0x2000, 0x2001, 0x2002,
  0x2003, 0x2004, 0x2005, 0x2006, 0x2007, 0x2008, 0x2009, 0x200a, 0x2028, 0x2029, 0x202f, 0x205f,
  0x3000,
];

test("isBlank agrees with the fixed list of 25 White_Space code points", () => {
  assert.equal(new Set(WHITE_SPACE).size, 25);
  const listed = new Set(WHITE_SPACE);
  for (let codePoint = 0; codePoint <= 0x10ffff; codePoint++) {
    if (codePoint >= 0xd800 && codePoint <= 0xdfff) continue;
    const text = String.fromCodePoint(codePoint);
    assert.equal(isBlank(text), listed.has(codePoint), `U+${codePoint.toString(16)}`);
  }
  assert.ok(isBlank(""));
  assert.ok(isBlank(String.fromCodePoint(...WHITE_SPACE)));
  assert.ok(!isBlank(`${String.fromCodePoint(0x00a0)}a`));
  // U+001C to U+001F are not White_Space, unlike .NET's `char.IsWhiteSpace`.
  for (const codePoint of [0x1c, 0x1d, 0x1e, 0x1f]) {
    assert.ok(!isBlank(String.fromCodePoint(codePoint)), `U+${codePoint.toString(16)}`);
  }
});

test("string constants: blank rejected, U+001C accepted, other text kept exactly", () => {
  for (const bad of ["", " ", "\t", "\n", " \t\r\n", " "]) {
    assert.equal(unwrapErr(Constant.string(bad)).kind, "emptySymbol", JSON.stringify(bad));
  }
  assert.equal(str("\u001c").value, "\u001c");
  assert.equal(str("Old Tom").value, "Old Tom");
  assert.equal(str("  Old Tom \n").value, "  Old Tom \n");
});

test("functors and variable names accept U+001C to U+001F alone", () => {
  assert.equal(unwrap(Fact.create("\u001c", [])).functor, "\u001c");
  assert.equal(variable("\u001f").name, "\u001f");
});

test("variable toString: ?tree and ?tree#17", () => {
  assert.equal(variable("tree").toString(), "?tree");
  assert.equal(mintVariable("tree", 17).toString(), "?tree#17");
});

test("variable keys cannot collide across name/generation splits", () => {
  assert.notEqual(keyOf(mintVariable("a", 1)), keyOf(variable("a#1")));
});

test("Term guards discriminate variables from constants", () => {
  const c: Term = str("oak3");
  const v: Term = variable("tree");
  assert.ok(isConstant(c) && !isVariable(c));
  assert.ok(isVariable(v) && !isConstant(v));
  assert.ok(!isConstant(v) && !isVariable(c));
});

test("instances are frozen", () => {
  for (const x of [str("a"), Constant.long(1n), dbl(1), Constant.bool(true), variable("v")]) {
    assert.ok(Object.isFrozen(x));
  }
});

test("canonical key is not an own enumerable property", () => {
  for (const x of [str("a"), variable("v")]) {
    assert.deepEqual(
      Object.keys(x).sort(),
      x instanceof Variable ? ["generation", "name"] : ["kind", "value"],
    );
  }
});
