import assert from "node:assert/strict";
import { State } from "../../src/fact_store/state.ts";
import { Goal } from "../../src/planner/goal.ts";
import { Fact, GroundFact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import { Constant, type Term, type TermError, Variable } from "../../src/unification/term.ts";

function unwrap<T>(r: Result<T, TermError>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const gfact = (functor: string, ...args: string[]) =>
  unwrap(GroundFact.create(functor, args.map((a) => unwrap(Constant.string(a)))));
const pattern = (functor: string, ...args: Term[]) => unwrap(Fact.create(functor, args));
const v = (n: string) => unwrap(Variable.create(n));
const c = (s: string) => unwrap(Constant.string(s));
const E = Substitution.EMPTY;

Deno.test("ground goal with every condition present is satisfied with empty bindings", () => {
  const state = State.fromFacts([gfact("mature", "oak3"), gfact("axeAvailable")]);
  const goal = Goal.of([pattern("mature", c("oak3")), pattern("axeAvailable")]);
  assert.ok(goal.isSatisfiedBy(state)?.equals(E));
});

Deno.test("ground goal with one condition absent is not satisfied", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const goal = Goal.of([pattern("mature", c("oak3")), pattern("axeAvailable")]);
  assert.equal(goal.isSatisfiedBy(state), undefined);
  assert.equal([...goal.satisfy(state)].length, 0);
});

Deno.test("existential goal binds the variable back to the caller", () => {
  const state = State.fromFacts([gfact("log", "oak3")]);
  const x = v("x");
  const bindings = Goal.of([pattern("log", x)]).isSatisfiedBy(state);
  assert.ok(bindings !== undefined);
  assert.equal(bindings.walk(x).toString(), "oak3");
});

Deno.test("shared variable needs one object meeting both conditions", () => {
  const state = State.fromFacts([gfact("log", "oak3"), gfact("felled", "birch7")]);
  const x = v("x");
  const goal = Goal.of([pattern("log", x), pattern("felled", x)]);
  assert.equal(goal.isSatisfiedBy(state), undefined);
  assert.equal([...goal.satisfy(state)].length, 0);
});

Deno.test("shared variable is consistent across every solution", () => {
  const state = State.fromFacts([
    gfact("log", "oak3"),
    gfact("log", "birch7"),
    gfact("felled", "oak3"),
    gfact("felled", "cedar1"),
  ]);
  const x = v("x");
  const solutions = [...Goal.of([pattern("log", x), pattern("felled", x)]).satisfy(state)];
  assert.equal(solutions.length, 1);
  assert.equal(solutions[0].walk(x).toString(), "oak3");
});

Deno.test("shared variable prunes the cross product to consistent pairs", () => {
  const state = State.fromFacts([
    gfact("log", "oak3"),
    gfact("log", "birch7"),
    gfact("mature", "oak3"),
    gfact("mature", "birch7"),
    gfact("mature", "cedar1"),
  ]);
  const x = v("x");
  assert.equal([...Goal.of([pattern("log", x), pattern("mature", x)]).satisfy(state)].length, 2);
});

Deno.test("multiple solutions are all enumerated", () => {
  const state = State.fromFacts([gfact("mature", "oak3"), gfact("mature", "birch7")]);
  const t = v("t");
  const bound = [...Goal.of([pattern("mature", t)]).satisfy(state)].map((s) =>
    s.walk(t).toString()
  );
  assert.deepEqual(bound.sort(), ["birch7", "oak3"]);
});

Deno.test("empty goal yields Substitution.EMPTY exactly once", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const goal = Goal.of([]);
  const solutions = [...goal.satisfy(state)];
  assert.equal(solutions.length, 1);
  assert.equal(solutions[0], E);
  assert.equal(goal.isSatisfiedBy(state), E);
  assert.equal([...goal.satisfy(State.empty())].length, 1);
});

Deno.test("unsatisfiable goal enumerates nothing", () => {
  const state = State.fromFacts([gfact("mature", "oak3")]);
  const goal = Goal.of([pattern("axeAvailable")]);
  assert.equal([...goal.satisfy(state)].length, 0);
  assert.equal(goal.isSatisfiedBy(state), undefined);
});

Deno.test("satisfy is lazy: nothing is computed until pulled, and only as far as pulled", () => {
  const state = State.fromFacts([
    gfact("mature", "oak3"),
    gfact("mature", "birch7"),
    gfact("mature", "cedar1"),
  ]);
  const t = v("t");
  const goal = Goal.of([pattern("mature", t)]);
  const comparisons: string[] = [];
  const spying = State.fromFacts(state.facts(), (a, b) => {
    comparisons.push(a.toString());
    return a.toString().localeCompare(b.toString());
  });
  const it = goal.satisfy(spying);
  assert.equal(comparisons.length, 0, "creating the iterator does no work");
  const first = it.next();
  assert.equal(first.done, false);
  assert.equal(first.value.walk(t).toString(), "birch7");
  // The remaining solutions are still pending in the same iterator.
  assert.equal([...it].length, 2);
  assert.equal(goal.isSatisfiedBy(state) !== undefined, true);
});

Deno.test("early failure short-circuits later conditions without touching their candidates", () => {
  let consulted = false;
  const state = State.fromFacts(
    [gfact("mature", "oak3"), gfact("mature", "birch7")],
    () => {
      consulted = true;
      return 0;
    },
  );
  const goal = Goal.of([pattern("axeAvailable"), pattern("mature", v("t"))]);
  assert.equal([...goal.satisfy(state)].length, 0);
  assert.equal(consulted, false);
});

Deno.test("first-solution short-circuit never enumerates later conditions' buckets", () => {
  let consulted = 0;
  const state = State.fromFacts(
    [gfact("a", "1"), gfact("a", "2"), gfact("b", "1"), gfact("b", "2")],
    () => {
      consulted++;
      return 0;
    },
  );
  const goal = Goal.of([pattern("a", v("x")), pattern("b", v("y"))]);
  const it = goal.satisfy(state);
  it.next();
  const afterFirst = consulted;
  assert.equal([...it].length, 3);
  assert.ok(consulted > afterFirst, "remaining solutions were computed only on later pulls");
});

Deno.test("goals with the same conditions in the same order are equal", () => {
  const a = Goal.of([pattern("mature", c("oak3")), pattern("axeAvailable")]);
  const b = Goal.of([pattern("mature", c("oak3")), pattern("axeAvailable")]);
  assert.ok(a.equals(b));
  assert.ok(Goal.of([]).equals(Goal.of([])));
});

Deno.test("goals differing in conditions, count or order are not equal", () => {
  const m = pattern("mature", c("oak3"));
  const ax = pattern("axeAvailable");
  assert.ok(!Goal.of([m]).equals(Goal.of([pattern("mature", c("birch7"))])));
  assert.ok(!Goal.of([m]).equals(Goal.of([m, ax])));
  assert.ok(!Goal.of([m, ax]).equals(Goal.of([ax, m])));
});

Deno.test("conditions returns the conjunction in order and is frozen and copied", () => {
  const m = pattern("mature", c("oak3"));
  const ax = pattern("axeAvailable");
  const input = [m, ax];
  const goal = Goal.of(input);
  input.push(m);
  assert.deepEqual(goal.conditions, [m, ax]);
  assert.ok(Object.isFrozen(goal.conditions));
  assert.ok(Object.isFrozen(goal));
});

const DEPTH = 20_000;

Deno.test("a 20,000-condition ground goal is satisfied without exhausting the stack", () => {
  const names = Array.from({ length: DEPTH }, (_, i) => `n${i}`);
  const state = State.fromFacts(names.map((n) => gfact("p", n)));
  const goal = Goal.of(names.map((n) => pattern("p", c(n))));
  assert.equal(goal.isSatisfiedBy(state), E);
  assert.equal([...goal.satisfy(state)].length, 1);
});

Deno.test("a 20,000-link variable chain is satisfied without exhausting the stack", () => {
  const facts = Array.from({ length: DEPTH }, (_, i) => gfact(`e${i}`, `n${i}`, `n${i + 1}`));
  const state = State.fromFacts(facts);
  const vars = Array.from({ length: DEPTH + 1 }, (_, i) => v(`x${i}`));
  const goal = Goal.of(
    Array.from({ length: DEPTH }, (_, i) => pattern(`e${i}`, vars[i], vars[i + 1])),
  );
  const solution = goal.isSatisfiedBy(state);
  assert.ok(solution !== undefined);
  assert.equal(solution.walk(vars[DEPTH]).toString(), `n${DEPTH}`);
});
