import assert from "node:assert/strict";
import { Fact, factKeyOf, GroundFact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import { Constant, type Term, TermError, Variable } from "../../src/unification/term.ts";

function unwrap<T>(r: Result<T, TermError>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const str = (s: string) => unwrap(Constant.string(s));
const v = (n: string) => unwrap(Variable.create(n));
const fact = (f: string, ...args: Term[]) => unwrap(Fact.create(f, args));
const ground = (f: string, ...args: Constant[]) => unwrap(GroundFact.create(f, args));

Deno.test("Fact.create rejects empty and blank functors", () => {
  for (const bad of ["", "  ", "\u0085", "\t\n"]) {
    const r = Fact.create(bad, []);
    assert.ok(!r.ok);
    assert.equal(r.error.kind, "emptySymbol");
    const g = GroundFact.create(bad, []);
    assert.ok(!g.ok);
    assert.equal(g.error.kind, "emptySymbol");
  }
});

Deno.test("Fact exposes functor, args, arity and caches groundness", () => {
  const f = fact("mature", v("tree"));
  assert.equal(f.functor, "mature");
  assert.equal(f.arity, 1);
  assert.equal(f.isGround, false);
  assert.equal(f.toGround(), undefined);
  const g = fact("mature", str("oak3"));
  assert.equal(g.isGround, true);
  assert.equal(fact("axeAvailable").isGround, true);
  assert.equal(fact("axeAvailable").arity, 0);
});

Deno.test("held arrays are copied and frozen", () => {
  const input: Term[] = [str("a")];
  const f = fact("p", ...input);
  const f2 = unwrap(Fact.create("p", input));
  input.push(str("b"));
  assert.equal(f2.arity, 1);
  assert.ok(Object.isFrozen(f));
  assert.ok(Object.isFrozen(f.args));
  const cin = [str("a")];
  const g = unwrap(GroundFact.create("p", cin));
  cin.push(str("b"));
  assert.equal(g.arity, 1);
  assert.ok(Object.isFrozen(g));
  assert.ok(Object.isFrozen(g.args));
});

Deno.test("toGround and toFact round-trip", () => {
  const f = fact("at", str("oak3"), Constant.long(4n));
  const g = f.toGround();
  assert.ok(g !== undefined);
  assert.equal(g.functor, "at");
  assert.deepEqual(g.args.map((a) => a.toString()), ["oak3", "4"]);
  assert.ok(g.toFact().equals(f));
  assert.ok(g.toFact().isGround);
  // rewraps share the already-frozen args array rather than copying it
  assert.equal(g.toFact().args, g.args);
  assert.equal(g.toFact().toGround()?.args, g.args);
  assert.equal(factKeyOf(g.toFact()), factKeyOf(g));
  assert.ok(Object.isFrozen(g.toFact()));
});

Deno.test("equality is structural across both classes in both directions", () => {
  const f = fact("at", str("oak3"), Constant.long(4n));
  const g = ground("at", str("oak3"), Constant.long(4n));
  assert.ok(f.equals(g));
  assert.ok(g.equals(f));
  assert.ok(f.equals(fact("at", str("oak3"), Constant.long(4n))));
  assert.ok(g.equals(ground("at", str("oak3"), Constant.long(4n))));
  assert.ok(!f.equals(ground("at", str("oak3"), Constant.long(5n))));
  assert.ok(!g.equals(fact("at", str("oak3"))));
  assert.ok(!g.equals(fact("at", str("oak3"), v("x"))));
  assert.ok(!fact("at", v("x")).equals(g));
  assert.ok(!fact("a", str("b")).equals(fact("a", str("b"), str("b"))));
  // kinds never coerce
  assert.ok(!fact("p", Constant.long(1n)).equals(ground("p", unwrap(Constant.double(1)))));
  assert.ok(!fact("p", str("true")).equals(fact("p", Constant.bool(true))));
});

Deno.test("keys agree for twins and distinguish distinct facts", () => {
  const f = fact("at", str("oak3"), Constant.long(4n));
  const g = ground("at", str("oak3"), Constant.long(4n));
  assert.equal(factKeyOf(f), factKeyOf(g));
  assert.equal(factKeyOf(f), factKeyOf(g.toFact()));
  assert.notEqual(factKeyOf(f), factKeyOf(fact("at", str("oak3"), Constant.long(5n))));
  // separator-injection must not collide
  assert.notEqual(
    factKeyOf(fact("a", str("b,c"))),
    factKeyOf(fact("a", str("b"), str("c"))),
  );
  assert.notEqual(factKeyOf(fact("a", str("b"))), factKeyOf(fact("a", v("b"))));
  assert.notEqual(factKeyOf(fact("a")), factKeyOf(fact("a", str("a"))));
});

Deno.test("toString renders mature(?tree) and bare zero-arity functors", () => {
  assert.equal(fact("mature", v("tree")).toString(), "mature(?tree)");
  assert.equal(fact("axeAvailable").toString(), "axeAvailable");
  assert.equal(ground("axeAvailable").toString(), "axeAvailable");
  assert.equal(fact("at", str("oak3"), Constant.long(4n)).toString(), "at(oak3, 4)");
  assert.equal(ground("at", str("oak3"), Constant.bool(true)).toString(), "at(oak3, true)");
});
