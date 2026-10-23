import assert from "node:assert/strict";
import { State } from "../../src/fact_store/state.ts";
import { unsatisfiedConditionCount } from "../../src/planner/heuristics.ts";
import { Fact, GroundFact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import { Constant, type Term, Variable } from "../../src/unification/term.ts";
import { unifyTerms } from "../../src/unification/unify.ts";

function unwrap<T, E extends { message: string }>(r: Result<T, E>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const c = (s: string) => unwrap(Constant.string(s));
const gfact = (functor: string, ...args: string[]) =>
  unwrap(GroundFact.create(functor, args.map(c)));
const pattern = (functor: string, ...args: Term[]) => unwrap(Fact.create(functor, args));

Deno.test("counts conditions with no match in the initial state", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const open = [pattern("mature", c("oak3")), pattern("hasAxe")];
  assert.equal(unsatisfiedConditionCount(open, Substitution.EMPTY, state), 1);
});

Deno.test("all conditions satisfiable yields zero", () => {
  const state = State.fromFacts([gfact("mature", "oak3"), gfact("hasAxe")]);
  const open = [pattern("mature", c("oak3")), pattern("hasAxe")];
  assert.equal(unsatisfiedConditionCount(open, Substitution.EMPTY, state), 0);
});

Deno.test("an empty open set yields zero", () => {
  assert.equal(unsatisfiedConditionCount([], Substitution.EMPTY, State.empty()), 0);
});

Deno.test("a variable condition is satisfiable when any fact matches", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const x = unwrap(Variable.create("x"));
  assert.equal(unsatisfiedConditionCount([pattern("mature", x)], Substitution.EMPTY, state), 0);
});

Deno.test("accumulated bindings constrain the match", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const x = unwrap(Variable.create("x"));
  const theta = unifyTerms(x, c("birch7"), Substitution.EMPTY);
  assert.ok(theta !== undefined);
  assert.equal(unsatisfiedConditionCount([pattern("mature", x)], theta, state), 1);
});
