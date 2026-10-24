import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/state.ts";
import { unsatisfiedConditionCount } from "../../src/planner/heuristics.ts";
import { Fact, GroundFact } from "../../src/unification/fact.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import { type Term, Variable } from "../../src/unification/term.ts";
import { unifyTerms } from "../../src/unification/unify.ts";
import { c, unwrap } from "../helpers.ts";

const gfact = (functor: string, ...args: string[]): GroundFact =>
  unwrap(GroundFact.create(functor, args.map(c)));
const pattern = (functor: string, ...args: Term[]): Fact => unwrap(Fact.create(functor, args));

test("counts conditions with no match in the initial state", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const open = [pattern("mature", c("oak3")), pattern("hasAxe")];
  assert.equal(unsatisfiedConditionCount(open, Substitution.EMPTY, state), 1);
});

test("all conditions satisfiable yields zero", () => {
  const state = State.fromFacts([gfact("mature", "oak3"), gfact("hasAxe")]);
  const open = [pattern("mature", c("oak3")), pattern("hasAxe")];
  assert.equal(unsatisfiedConditionCount(open, Substitution.EMPTY, state), 0);
});

test("an empty open set yields zero", () => {
  assert.equal(unsatisfiedConditionCount([], Substitution.EMPTY, State.empty()), 0);
});

test("a variable condition is satisfiable when any fact matches", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const x = unwrap(Variable.create("x"));
  assert.equal(unsatisfiedConditionCount([pattern("mature", x)], Substitution.EMPTY, state), 0);
});

test("accumulated bindings constrain the match", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const x = unwrap(Variable.create("x"));
  const theta = unifyTerms(x, c("birch7"), Substitution.EMPTY);
  assert.ok(theta !== undefined);
  assert.equal(unsatisfiedConditionCount([pattern("mature", x)], theta, state), 1);
});
