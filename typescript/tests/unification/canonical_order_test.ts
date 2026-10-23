import assert from "node:assert/strict";
import { compareCanonical, Fact, GroundFact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import {
  Constant,
  mintVariable as mint,
  type Term,
  TermError,
  Variable,
} from "../../src/unification/term.ts";

function unwrap<T>(r: Result<T, TermError>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const str = (s: string) => unwrap(Constant.string(s));
const dbl = (d: number) => unwrap(Constant.double(d));
const v = (n: string) => unwrap(Variable.create(n));
const fact = (f: string, ...args: Term[]) => unwrap(Fact.create(f, args));

const sign = (n: number) => Math.sign(n);
function less(a: Fact | GroundFact, b: Fact | GroundFact) {
  assert.equal(sign(compareCanonical(a, b)), -1, `${a} < ${b}`);
  assert.equal(sign(compareCanonical(b, a)), 1, `${b} > ${a}`);
}
function same(a: Fact | GroundFact, b: Fact | GroundFact) {
  assert.equal(compareCanonical(a, b), 0, `${a} == ${b}`);
  assert.equal(compareCanonical(b, a), 0);
}

Deno.test("functor compares by code point, not UTF-16 code unit", () => {
  // U+1F600 is a surrogate pair (0xD83D..) in UTF-16, so `<` puts it before U+FF5E.
  const astral = "\u{1F600}";
  const bmp = "～";
  assert.ok(astral < bmp, "premise: UTF-16 order puts the astral character first");
  less(fact(bmp), fact(astral));
  less(fact("abc"), fact("abd"));
  less(fact("a"), fact("ab"));
});

Deno.test("functor outranks arity, arity outranks arguments", () => {
  less(fact("a", str("z"), str("z")), fact("b"));
  less(fact("p", str("z")), fact("p", str("a"), str("a")));
  less(fact("p"), fact("p", str("a")));
});

Deno.test("constants come before variables", () => {
  less(fact("p", str("z")), fact("p", v("a")));
  less(fact("p", Constant.bool(true)), fact("p", v("a")));
});

Deno.test("constant kinds order string < long < double < bool", () => {
  less(fact("p", str("z")), fact("p", Constant.long(0n)));
  less(fact("p", Constant.long(100n)), fact("p", dbl(-5)));
  less(fact("p", dbl(1e9)), fact("p", Constant.bool(false)));
});

Deno.test("within-kind comparison: strings by code point, longs as bigint, doubles, bools", () => {
  less(fact("p", str("～")), fact("p", str("\u{1F600}")));
  less(fact("p", Constant.long(2n)), fact("p", Constant.long(10n)));
  less(fact("p", Constant.long(-1n)), fact("p", Constant.long(0n)));
  less(
    fact("p", Constant.long(9007199254740993n)),
    fact("p", Constant.long(9007199254740994n)),
  );
  less(fact("p", dbl(-2.5)), fact("p", dbl(1.5)));
  less(fact("p", dbl(2)), fact("p", dbl(10)));
  less(fact("p", Constant.bool(false)), fact("p", Constant.bool(true)));
});

Deno.test("-0 equals 0", () => {
  same(fact("p", dbl(-0)), fact("p", dbl(0)));
});

Deno.test("variables compare by name (code point) then generation", () => {
  less(fact("p", v("a")), fact("p", v("b")));
  less(fact("p", v("～")), fact("p", v("\u{1F600}")));
  const a0 = v("a");
  // generation order via the internal minting helper
  less(fact("p", a0), fact("p", mint("a", 1)));
  less(fact("p", mint("a", 1)), fact("p", mint("a", 2)));
  less(fact("p", mint("a", 9)), fact("p", v("b")));
});

Deno.test("arguments compare left to right", () => {
  less(fact("p", str("a"), str("z")), fact("p", str("b"), str("a")));
  less(fact("p", str("a"), str("a")), fact("p", str("a"), str("b")));
});

Deno.test("Fact and GroundFact compare identically; structural twins are equal", () => {
  const f = fact("p", str("a"), Constant.long(1n));
  const g = unwrap(GroundFact.create("p", [str("a"), Constant.long(1n)]));
  same(f, g);
  const g2 = unwrap(GroundFact.create("p", [str("a"), Constant.long(2n)]));
  less(g, g2);
  less(f, g2);
  less(g, fact("p", str("a"), v("x")));
});
