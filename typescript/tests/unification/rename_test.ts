import assert from "node:assert/strict";
import { Fact } from "../../src/unification/fact.ts";
import { Renaming } from "../../src/unification/rename.ts";
import type { Result } from "../../src/unification/result.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import {
  Constant,
  mintVariable,
  type Term,
  type TermError,
  Variable,
} from "../../src/unification/term.ts";
import { unifyFacts } from "../../src/unification/unify.ts";

function unwrap<T>(r: Result<T, TermError>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const str = (s: string) => unwrap(Constant.string(s));
const v = (n: string) => unwrap(Variable.create(n));
const fact = (f: string, ...args: Term[]) => unwrap(Fact.create(f, args));

Deno.test("renaming the same variable twice through one instance gives the same fresh variable", () => {
  const renaming = Renaming.fresh();
  const tree = v("tree");
  const first = renaming.rename(tree);
  const second = renaming.rename(tree);
  assert.ok(first.equals(second));
  assert.ok(!first.equals(tree));
  assert.equal(first.name, "tree");
  assert.notEqual(first.generation, 0);
});

Deno.test("applyTerm passes constants through and shares the cache with rename", () => {
  const renaming = Renaming.fresh();
  const oak3 = str("oak3");
  assert.equal(renaming.applyTerm(oak3), oak3);
  const viaRename = renaming.rename(v("tree"));
  const viaApply = renaming.applyTerm(v("tree"));
  assert.ok(viaApply instanceof Variable && viaApply.equals(viaRename));
});

Deno.test("applyFact maps a shared variable to one fresh variable across facts", () => {
  const renaming = Renaming.fresh();
  const mature = renaming.applyFact(fact("mature", v("tree")));
  const holds = renaming.applyFact(fact("holds", v("who"), v("tree")));
  assert.ok((mature.args[0] as Variable).equals(holds.args[1] as Variable));
  assert.ok(!(mature.args[0] as Variable).equals(v("tree")));
  assert.ok(!(holds.args[0] as Variable).equals(v("who")));
});

Deno.test("applyFact leaves constant arguments unchanged", () => {
  const applied = Renaming.fresh().applyFact(fact("at", str("agent"), v("place")));
  assert.equal(applied.functor, "at");
  assert.ok((applied.args[0] as Constant).equals(str("agent")));
  assert.ok(!(applied.args[1] as Variable).equals(v("place")));
});

Deno.test("applyFact on a ground fact returns the same instance", () => {
  const ground = fact("mature", str("oak3"));
  assert.equal(Renaming.fresh().applyFact(ground), ground);
});

Deno.test("two instances renaming the same variable produce disjoint fresh variables", () => {
  const tree = v("tree");
  assert.ok(!Renaming.fresh().rename(tree).equals(Renaming.fresh().rename(tree)));
});

Deno.test("two instances renaming the same pattern share no variables", () => {
  const pattern = fact("mature", v("tree"));
  const a = Renaming.fresh().applyFact(pattern);
  const b = Renaming.fresh().applyFact(pattern);
  assert.ok(!a.equals(b));
  assert.ok(!(a.args[0] as Variable).equals(b.args[0] as Variable));
});

Deno.test("renamed copies unify independently against different constants", () => {
  const pattern = fact("mature", v("tree"));
  const copyA = Renaming.fresh().applyFact(pattern);
  const copyB = Renaming.fresh().applyFact(pattern);
  const boundOnA = unifyFacts(copyA, fact("mature", str("oak3")), Substitution.EMPTY);
  assert.ok(boundOnA !== undefined);
  const boundOnBoth = unifyFacts(copyB, fact("mature", str("birch7")), boundOnA);
  assert.ok(boundOnBoth !== undefined);
  assert.ok((boundOnBoth.walk(copyA.args[0]) as Constant).equals(str("oak3")));
  assert.ok((boundOnBoth.walk(copyB.args[0]) as Constant).equals(str("birch7")));
});

Deno.test("re-renaming a generated variable replaces the generation rather than stacking", () => {
  const first = Renaming.fresh().rename(v("tree"));
  const again = Renaming.fresh().rename(first);
  assert.equal(again.name, "tree");
  assert.notEqual(again.generation, first.generation);
  assert.ok(again.toString().startsWith("?tree#"));
  assert.equal(again.toString().split("#").length, 2);
});

Deno.test("re-renaming a variable with a huge generation still replaces it", () => {
  const huge = mintVariable("tree", Number.MAX_SAFE_INTEGER);
  const renamed = Renaming.fresh().rename(huge);
  assert.equal(renamed.name, "tree");
  assert.notEqual(renamed.generation, Number.MAX_SAFE_INTEGER);
  assert.ok(renamed.toString().startsWith("?tree#"));
});

Deno.test("many instances in a loop yield pairwise-distinct generations", () => {
  const seen = new Set<number>();
  const count = 10_000;
  for (let i = 0; i < count; i++) {
    seen.add(Renaming.fresh().rename(v(`v${i}`)).generation);
  }
  assert.equal(seen.size, count);
  assert.ok(!seen.has(0));
});

Deno.test("a Renaming instance is frozen yet still renames consistently", () => {
  const renaming = Renaming.fresh();
  assert.ok(Object.isFrozen(renaming));
  const tree = v("tree");
  assert.ok(renaming.rename(tree).equals(renaming.rename(tree)));
});
