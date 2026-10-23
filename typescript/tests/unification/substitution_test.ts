import assert from "node:assert/strict";
import { Fact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import { bind, Substitution } from "../../src/unification/substitution.ts";
import { Constant, type Term, type TermError, Variable } from "../../src/unification/term.ts";

function unwrap<T>(r: Result<T, TermError>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const str = (s: string) => unwrap(Constant.string(s));
const v = (n: string) => unwrap(Variable.create(n));
const fact = (f: string, ...args: Term[]) => unwrap(Fact.create(f, args));
const E = Substitution.EMPTY;
const [oak3, birch7, camp, junk, a, b] = ["oak3", "birch7", "camp", "junk", "a", "b"].map(str);
const [x, y, z] = ["x", "y", "z"].map(v);

Deno.test("empty has no bindings", () => {
  assert.equal(E.size, 0);
  assert.equal([...E.entries()].length, 0);
  assert.ok(E.equals(Substitution.EMPTY));
});

Deno.test("walk: unbound variable, constant, direct and chained bindings", () => {
  assert.equal(E.walk(x), x);
  assert.equal(E.walk(oak3), oak3);
  assert.equal(bind(E, x, oak3).walk(x), oak3);
  const chain = bind(bind(E, x, y), y, oak3);
  assert.equal(chain.walk(x), oak3);
  assert.equal(chain.apply(x), oak3);
  assert.equal(bind(E, x, y).walk(x), y);
});

Deno.test("get is one hop while walk follows the whole chain", () => {
  const theta = bind(bind(E, x, y), y, oak3);
  assert.equal(theta.get(x), y);
  assert.equal(theta.walk(x), oak3);
  assert.equal(E.get(x), undefined);
});

Deno.test("applyFact substitutes through chains in every position", () => {
  const theta = bind(bind(E, v("log"), v("tree")), v("tree"), oak3);
  const applied = theta.applyFact(fact("at", v("log"), v("tree")));
  assert.ok(applied.equals(fact("at", oak3, oak3)));
});

Deno.test("applyFact returns the same instance when nothing changes", () => {
  const ground = fact("mature", oak3);
  assert.equal(bind(E, x, oak3).applyFact(ground), ground);
  const open = fact("at", str("agent"), v("place"));
  assert.equal(E.applyFact(open), open);
  assert.equal(bind(E, x, oak3).applyFact(open), open);
});

Deno.test("applyFact substitutes only the bound arguments", () => {
  const theta = bind(E, v("place"), camp);
  const applied = theta.applyFact(fact("at", str("agent"), v("place"), v("other")));
  assert.ok(applied.equals(fact("at", str("agent"), camp, v("other"))));
});

Deno.test("bind returns a new instance and ancestors stay valid", () => {
  const withX = bind(E, x, oak3);
  const withXY = bind(withX, y, birch7);
  assert.equal(E.size, 0);
  assert.equal(withX.size, 1);
  assert.equal(withX.walk(x), oak3);
  assert.equal(withX.get(y), undefined);
  assert.equal(withXY.size, 2);
  assert.equal(withXY.walk(x), oak3);
  assert.equal(withXY.walk(y), birch7);
});

Deno.test("size counts distinct variables and entries yields the newest binding, oldest first", () => {
  const theta = bind(bind(bind(E, x, junk), y, birch7), x, oak3);
  assert.equal(theta.size, 2);
  const pairs = [...theta.entries()];
  assert.deepEqual(pairs.map(([k]) => k.name), ["y", "x"]);
  assert.equal(pairs[1][1], oak3);
});

Deno.test("equality: same bindings, any binding order", () => {
  assert.ok(bind(E, x, oak3).equals(bind(E, x, oak3)));
  const p = bind(bind(E, x, oak3), y, birch7);
  const q = bind(bind(E, y, birch7), x, oak3);
  assert.ok(p.equals(q) && q.equals(p));
});

Deno.test("equality: different bindings or variable sets are unequal", () => {
  assert.ok(!bind(E, x, oak3).equals(bind(E, x, birch7)));
  assert.ok(!bind(E, x, oak3).equals(bind(E, y, oak3)));
  assert.ok(!bind(E, x, oak3).equals(E));
  assert.ok(!E.equals(bind(E, x, oak3)));
});

Deno.test("equality follows walked resolution, not literal chain shape", () => {
  const indirect = bind(bind(E, x, y), y, a);
  const direct = bind(bind(E, y, a), x, a);
  assert.ok(indirect.equals(direct) && direct.equals(indirect));
});

Deno.test("equality: different unbound terminals are unequal", () => {
  assert.ok(!bind(E, x, y).equals(bind(E, x, z)));
});

function longIndirect(prefix: string, count: number, terminal: Term): Substitution {
  const vars = Array.from({ length: count }, (_, i) => v(`${prefix}${i}`));
  let theta = E;
  for (let i = count - 1; i >= 0; i--) {
    theta = bind(theta, vars[i], i + 1 === count ? terminal : vars[i + 1]);
  }
  return theta;
}

function longDirect(prefix: string, count: number, terminal: Constant, last = terminal) {
  let theta = E;
  for (let i = 0; i < count; i++) {
    theta = bind(theta, v(`${prefix}${i}`), i + 1 === count ? last : terminal);
  }
  return theta;
}

Deno.test("long chains: equal despite different shape, unequal on one differing terminal", () => {
  assert.ok(longIndirect("v", 40, a).equals(longDirect("v", 40, a)));
  assert.ok(!longDirect("w", 40, a).equals(longDirect("w", 40, a, b)));
  assert.ok(!longIndirect("w", 40, a).equals(longIndirect("w", 40, b)));
});

Deno.test("mixed sizes: short and padded-long sides with shadowed bindings compare equal", () => {
  const short = bind(bind(bind(E, x, oak3), y, birch7), z, camp);
  let long = E;
  for (let i = 0; i < 40; i++) long = bind(bind(bind(long, x, junk), y, junk), z, junk);
  long = bind(bind(bind(long, x, oak3), y, birch7), z, camp);
  assert.ok(short.equals(long) && long.equals(short));
  const different = bind(bind(bind(long, x, oak3), y, birch7), z, str("different"));
  assert.ok(!short.equals(different) && !different.equals(short));
});

Deno.test("toString renders empty, single, and multiple bindings", () => {
  assert.equal(E.toString(), "{}");
  assert.equal(bind(E, x, oak3).toString(), "{?x ↦ oak3}");
  assert.equal(bind(bind(E, x, oak3), y, x).toString(), "{?x ↦ oak3, ?y ↦ ?x}");
});

Deno.test("equality is linear in chain length", () => {
  // Wall-clock timing, but the gap between linear (x8) and quadratic (x64) is wide: compare the
  // best of several runs at 2k and 16k links and allow a ratio of 30. Includes the indirect
  // chain, whose naive per-variable walk is quadratic.
  const best = (n: number): number => {
    const p = longIndirect("p", n, a);
    const q = longDirect("p", n, a);
    let min = Infinity;
    for (let run = 0; run < 7; run++) {
      const t0 = performance.now();
      assert.ok(p.equals(q));
      min = Math.min(min, performance.now() - t0);
    }
    return min;
  };
  best(2000); // warm up
  const small = best(2000);
  const large = best(16000);
  assert.ok(large / Math.max(small, 0.05) < 30, `2k: ${small}ms, 16k: ${large}ms`);
});
