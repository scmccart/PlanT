import assert from "node:assert/strict";
import { Fact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import { bind, Substitution } from "../../src/unification/substitution.ts";
import { Constant, type Term, type TermError, Variable } from "../../src/unification/term.ts";
import { unifyFacts, unifyTerms } from "../../src/unification/unify.ts";

function unwrap<T>(r: Result<T, TermError>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const str = (s: string) => unwrap(Constant.string(s));
const v = (n: string) => unwrap(Variable.create(n));
const fact = (f: string, ...args: Term[]) => unwrap(Fact.create(f, args));
const E = Substitution.EMPTY;
const [oak3, birch7, axe1, shed, agent] = ["oak3", "birch7", "axe1", "shed", "agent"].map(str);
const [x, y, z, tree, who, item] = ["x", "y", "z", "tree", "who", "item"].map(v);

/** Unifies terms and asserts the MGU post-condition on success. */
function checkedTerms(a: Term, b: Term, theta: Substitution): Substitution | undefined {
  const r = unifyTerms(a, b, theta);
  if (r) assert.ok(r.apply(a) === r.apply(b) || equalTerms(r.apply(a), r.apply(b)));
  return r;
}

/** Unifies facts and asserts the MGU post-condition on success. */
function checkedFacts(a: Fact, b: Fact, theta: Substitution): Substitution | undefined {
  const r = unifyFacts(a, b, theta);
  if (r) assert.ok(r.applyFact(a).equals(r.applyFact(b)), `MGU post-condition: ${a} vs ${b}`);
  return r;
}

function equalTerms(a: Term, b: Term): boolean {
  return a instanceof Variable ? b instanceof Variable && a.equals(b) : !(b instanceof Variable) &&
    a.equals(b);
}

// Worked examples: docs/reference/unification.md
// The `?x` vs `f(?x)` occurs-check row is inapplicable: facts are flat and `Fact` is not a
// `Term`, so a variable can never occur inside its own candidate binding; the situation is
// unrepresentable (see the @ts-expect-error test below).

/** The exact binding list of a substitution as `[variable, term]` strings, oldest first. */
function bindings(theta: Substitution | undefined): string[][] | undefined {
  return theta && [...theta.entries()].map(([k, t]) => [k.toString(), t.toString()]).sort();
}

Deno.test("worked example: identical constants succeed with no bindings", () => {
  assert.deepEqual(bindings(checkedTerms(oak3, oak3, E)), []);
});

Deno.test("worked example: distinct constants fail", () => {
  assert.equal(checkedTerms(oak3, birch7, E), undefined);
});

Deno.test("worked example: variable against constant binds the variable", () => {
  assert.deepEqual(bindings(checkedTerms(tree, oak3, E)), [["?tree", "oak3"]]);
});

Deno.test("worked example: two variables bind left to right", () => {
  assert.deepEqual(bindings(checkedTerms(x, y, E)), [["?x", "?y"]]);
});

Deno.test("worked example: occurs-check row is unrepresentable (Fact is not a Term)", () => {
  // Compile-time proof only; never invoked.
  const _rejected = () =>
    // @ts-expect-error a Fact cannot be passed where a Term is required
    unifyTerms(fact("f", x), x, E);
  assert.equal(typeof _rejected, "function");
});

Deno.test("worked example: mature(?tree) unifies with mature(oak3)", () => {
  const r = checkedFacts(fact("mature", tree), fact("mature", oak3), E);
  assert.deepEqual(bindings(r), [["?tree", "oak3"]]);
});

Deno.test("worked example: mismatched functors fail", () => {
  assert.equal(checkedFacts(fact("mature", tree), fact("sapling", oak3), E), undefined);
});

Deno.test("worked example: at(?x, ?x) against at(axe1, shed) fails", () => {
  assert.equal(checkedFacts(fact("at", x, x), fact("at", axe1, shed), E), undefined);
});

Deno.test("worked example: holds(?who, ?item) binds both variables", () => {
  const r = checkedFacts(fact("holds", who, item), fact("holds", agent, axe1), E);
  assert.deepEqual(bindings(r), [["?item", "axe1"], ["?who", "agent"]]);
});

// Silent-wrong-answer suite: one named test per failure mode

Deno.test("substitution threading: at(?x, ?x) vs at(axe1, shed) fails", () => {
  assert.equal(checkedFacts(fact("at", x, x), fact("at", axe1, shed), E), undefined);
});

Deno.test("substitution threading: at(?x, ?x) vs at(axe1, axe1) binds once", () => {
  const r = checkedFacts(fact("at", x, x), fact("at", axe1, axe1), E);
  assert.ok(r?.equals(bind(E, x, axe1)));
  assert.equal(r?.size, 1);
});

Deno.test("over-commitment: p(?x, ?y) vs p(?y, ?z) binds variable to variable", () => {
  const r = checkedFacts(fact("p", x, y), fact("p", y, z), E);
  assert.ok(r?.equals(bind(bind(E, x, y), y, z)));
  assert.equal(r?.get(x), y);
  assert.ok(r?.get(x) instanceof Variable);
});

Deno.test("chain walking: ?x -> ?y -> oak3 unifies ?x with oak3 unchanged", () => {
  const theta = bind(bind(E, x, y), y, oak3);
  const r = checkedTerms(x, oak3, theta);
  assert.ok(r?.equals(theta));
});

Deno.test("chain walking: a mismatch at the end of the chain still fails", () => {
  const theta = bind(bind(E, x, y), y, oak3);
  assert.equal(checkedTerms(x, birch7, theta), undefined);
});

Deno.test("extension respected: an incoming binding is not overridden", () => {
  const theta = bind(E, tree, oak3);
  assert.equal(checkedFacts(fact("mature", tree), fact("mature", birch7), theta), undefined);
  assert.equal(theta.size, 1);
});

Deno.test("extension respected: the incoming substitution is extended, not mutated", () => {
  const theta = bind(E, tree, oak3);
  const r = checkedFacts(fact("holds", who, tree), fact("holds", agent, oak3), theta);
  assert.ok(r?.equals(bind(bind(E, tree, oak3), who, agent)));
  assert.equal(theta.size, 1);
  assert.equal(theta.get(who), undefined);
});

Deno.test("variable cycle: ?x~?y then ?y~?x terminates without a self-loop", () => {
  const first = checkedTerms(x, y, E);
  assert.ok(first);
  const second = checkedTerms(y, x, first);
  assert.ok(second?.equals(first));
  assert.equal(second?.size, 1);
  assert.ok(equalTerms(second!.walk(x), second!.walk(y)));
});

Deno.test("same variable on both sides binds nothing", () => {
  const r = checkedTerms(x, x, E);
  assert.equal(r?.size, 0);
});

// Additional failure cases

Deno.test("facts with different arity fail", () => {
  assert.equal(checkedFacts(fact("at", agent), fact("at", agent, shed), E), undefined);
});

Deno.test("cross-type constants never unify", () => {
  const one = Constant.long(1n);
  const oneD = unwrap(Constant.double(1));
  const oneS = str("1");
  assert.equal(checkedTerms(one, oneD, E), undefined);
  assert.equal(checkedTerms(one, oneS, E), undefined);
  assert.equal(checkedTerms(oneD, oneS, E), undefined);
});

Deno.test("negative and positive zero doubles unify with no binding", () => {
  const r = checkedTerms(unwrap(Constant.double(-0)), unwrap(Constant.double(0)), E);
  assert.equal(r?.size, 0);
});

Deno.test("identical ground facts succeed with no new bindings", () => {
  const r = checkedFacts(fact("mature", oak3), fact("mature", oak3), E);
  assert.equal(r?.size, 0);
});
