// The limit value, the two tests of whether one is broken, and registration of limits (planner
// design "Limits"; ADR-0017). How a planning call uses them is in `limits_planning_test.ts`.

import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/state.ts";
import { conditionsBreach, Limit, startBreach } from "../../src/planner/limit.ts";
import { OperatorSchema } from "../../src/planner/schema.ts";
import { SchemaSet, type SchemaValidationError } from "../../src/planner/schema_set.ts";
import { Fact, type GroundFact } from "../../src/unification/fact.ts";
import { Substitution } from "../../src/unification/substitution.ts";
import { Constant, type Term, Variable } from "../../src/unification/term.ts";
import { unifyFacts } from "../../src/unification/unify.ts";

function must<T>(result: { ok: true; value: T } | { ok: false }): T {
  if (!result.ok) throw new Error("unexpected error");
  return result.value;
}

const v = (name: string): Variable => must(Variable.create(name));
// `?name` is a variable and anything else a string.
const term = (arg: string): Term =>
  arg.startsWith("?") ? v(arg.slice(1)) : must(Constant.string(arg));
const fact = (functor: string, ...args: string[]): Fact =>
  must(Fact.create(functor, args.map(term)));
const ground = (f: Fact): GroundFact => {
  const made = f.toGround();
  assert.ok(made !== undefined);
  return made;
};
const stateOf = (...facts: Fact[]): State => State.fromFacts(facts.map(ground));
const limit = (count: number, key: string[], ...patterns: Fact[]): Limit =>
  Limit.of(count, key.map(v), patterns);

const onePlace = limit(1, [], fact("at", "robot", "?place"));
const oneHome = limit(1, ["item"], fact("in", "?item", "?room"), fact("holding", "?item"));

const brokenBy = (
  l: Limit,
  conditions: Fact[],
  theta: Substitution = Substitution.EMPTY,
): boolean => conditionsBreach([l], conditions, theta) !== undefined;
const brokenFacts = (l: Limit, state: State): string[] | undefined =>
  startBreach([l], state)?.facts.map(String);

test("limit/a key is a set", () => {
  const pattern = fact("on", "?a", "?b");
  const once = limit(1, ["a", "b"], pattern);
  assert.ok(once.equals(limit(1, ["b", "a", "b"], pattern)));
  assert.equal(limit(1, ["b", "a", "b"], pattern).toString(), "limit 1 per ?a, ?b on(?a, ?b)");
  assert.ok(!once.equals(limit(1, ["a"], pattern)));
  assert.ok(!once.equals(limit(2, ["a", "b"], pattern)));
});

test("limit/the display form is the clause without its period", () => {
  assert.equal(oneHome.toString(), "limit 1 per ?item in(?item, ?room), holding(?item)");
  assert.equal(onePlace.toString(), "limit 1 at(robot, ?place)");
});

test("limit/a limit holds a copy of its lists and is frozen", () => {
  const patterns = [fact("p", "?x")];
  const made = Limit.of(1, [], patterns);
  patterns.push(fact("q", "?x"));
  assert.equal(made.patterns.length, 1);
  for (const value of [made, made.key, made.patterns]) assert.ok(Object.isFrozen(value));
});

test("limit/a state with one place keeps the limit and one with two breaks it", () => {
  assert.equal(brokenFacts(onePlace, stateOf(fact("at", "robot", "hall"))), undefined);
  const two = stateOf(
    fact("at", "robot", "lab"),
    fact("at", "cart", "hall"),
    fact("at", "robot", "hall"),
  );
  assert.deepEqual(brokenFacts(onePlace, two), ["at(robot, hall)", "at(robot, lab)"]);
});

test("limit/a key counts each value apart over two kinds of fact", () => {
  const apart = stateOf(fact("in", "badge", "office"), fact("holding", "parcel"));
  assert.equal(brokenFacts(oneHome, apart), undefined);
  const twice = stateOf(fact("in", "badge", "office"), fact("holding", "badge"));
  assert.equal(brokenFacts(oneHome, twice)?.length, 2);
});

test("limit/a repeated variable counts only facts with equal arguments", () => {
  const linked = limit(1, [], fact("linked", "?x", "?x"));
  const one = stateOf(fact("linked", "a", "a"), fact("linked", "a", "b"));
  assert.equal(brokenFacts(linked, one), undefined);
  const two = stateOf(fact("linked", "a", "a"), fact("linked", "b", "b"));
  assert.ok(brokenFacts(linked, two) !== undefined);
  // `linked(b, ?q)` can become a fact that does not count.
  assert.ok(!brokenBy(linked, [fact("linked", "a", "a"), fact("linked", "b", "?q")]));
  assert.ok(brokenBy(linked, [fact("linked", "a", "a"), fact("linked", "b", "b")]));
});

test("limit/a fact that matches two patterns counts once", () => {
  const both = limit(1, [], fact("at", "robot", "?p"), fact("at", "?u", "hall"));
  assert.equal(brokenFacts(both, stateOf(fact("at", "robot", "hall"))), undefined);
  assert.ok(!brokenBy(both, [fact("at", "robot", "hall")]));
});

test("limit/conditions that could be one fact break nothing", () => {
  assert.ok(!brokenBy(onePlace, [fact("at", "robot", "?x"), fact("at", "robot", "?y")]));
  assert.ok(!brokenBy(onePlace, [fact("at", "robot", "lab"), fact("at", "robot", "?y")]));
  assert.ok(brokenBy(onePlace, [fact("at", "robot", "lab"), fact("at", "robot", "office")]));
  // `?u` may be another unit.
  assert.ok(!brokenBy(onePlace, [fact("at", "robot", "lab"), fact("at", "?u", "office")]));
});

test("limit/unbound keys are the same only when they are one variable", () => {
  assert.ok(brokenBy(oneHome, [fact("in", "?i", "lab"), fact("holding", "?i")]));
  assert.ok(!brokenBy(oneHome, [fact("in", "?i", "lab"), fact("holding", "?j")]));

  const bound = unifyFacts(fact("k", "?i"), fact("k", "badge"), Substitution.EMPTY);
  assert.ok(bound !== undefined);
  const throughBindings = [fact("in", "?i", "lab"), fact("holding", "badge")];
  assert.ok(!brokenBy(oneHome, throughBindings));
  const breach = conditionsBreach([oneHome], throughBindings, bound);
  assert.deepEqual(breach?.conditions.map(String), ["holding(badge)", "in(badge, lab)"]);
});

test("limit/a count of two is broken by three", () => {
  const hands = limit(2, [], fact("holding", "?item", "?hand"));
  const three = ["a", "b", "c"].map((item) => fact("holding", item, "?h"));
  assert.ok(!brokenBy(hands, three.slice(0, 2)));
  assert.ok(brokenBy(hands, three));
});

test("limit/the first broken limit is the one named", () => {
  const hands = limit(1, [], fact("holding", "?item"));
  const conditions = [
    fact("holding", "a"),
    fact("holding", "b"),
    fact("at", "robot", "lab"),
    fact("at", "robot", "hall"),
  ];
  assert.equal(conditionsBreach([hands, onePlace], conditions, Substitution.EMPTY)?.limit, hands);
  assert.equal(startBreach([onePlace, hands], stateOf(...conditions))?.limit, onePlace);
});

// --- registration ---

const unwrapErrors = (
  limits: Limit[],
  schemas: OperatorSchema[] = [],
): ReadonlyArray<SchemaValidationError> => {
  const made = SchemaSet.create(schemas, limits);
  assert.ok(!made.ok);
  return made.error.errors;
};
const findings = (l: Limit): Array<[string, string]> =>
  unwrapErrors([l]).map((e: SchemaValidationError) => [e.kind, e.offendingSymbol]);
const schemaSet = (limits: Limit[]): SchemaSet => must(SchemaSet.create([chopLog()], limits));
const chopLog = (): OperatorSchema =>
  must(
    OperatorSchema.create({
      name: "ChopLog",
      parameters: [v("tree")],
      preconditions: [fact("mature", "?tree")],
      addList: [fact("log", "?tree")],
    }),
  );

test("limit/limits are read back in order", () => {
  const first = limit(1, [], fact("at", "?place"));
  const second = limit(2, [], fact("holding", "?item"));
  assert.deepEqual(schemaSet([second, first]).limits, [second, first]);
  assert.deepEqual(must(SchemaSet.create([])).limits, []);
  assert.ok(Object.isFrozen(schemaSet([first]).limits));
});

test("limit/sets that differ in a limit only are not equal", () => {
  const place = limit(1, [], fact("at", "?place"));
  assert.ok(schemaSet([place]).equals(schemaSet([place])));
  assert.ok(!schemaSet([place]).equals(schemaSet([])));
  assert.ok(!schemaSet([]).equals(schemaSet([place])));
});

test("limit/a count out of range is rejected", () => {
  for (const count of [0, -1, 1.5, Number.NaN, Limit.MAX_COUNT + 1]) {
    assert.deepEqual(findings(limit(count, [], fact("at", "?place"))), [
      ["limitCountOutOfRange", String(count)],
    ]);
  }
  assert.equal(Limit.MAX_COUNT, 2_147_483_647);
  assert.ok(SchemaSet.create([], [limit(Limit.MAX_COUNT, [], fact("at", "?place"))]).ok);
});

test("limit/a limit without a pattern is rejected", () => {
  assert.deepEqual(findings(limit(1, ["item"])), [["limitWithoutPattern", "limit 1 per ?item"]]);
});

test("limit/a key missing from a pattern is rejected", () => {
  const made = limit(1, ["item"], fact("in", "?item", "?room"), fact("handEmpty"));
  assert.deepEqual(findings(made), [["limitKeyNotInPattern", "?item"]]);
});

test("limit/a shared variable outside the key is rejected with the remedy", () => {
  const patterns = [fact("in", "?item", "?room"), fact("holding", "?item")];
  const errors = unwrapErrors([limit(1, [], ...patterns)]);
  assert.equal(errors.length, 1);
  assert.equal(errors[0].kind, "limitVariableShared");
  assert.equal(errors[0].offendingSymbol, "?item");
  assert.equal(errors[0].schemaName, "limit 1 in(?item, ?room), holding(?item)");
  assert.match(errors[0].message, /per \?item/);
  assert.ok(SchemaSet.create([], [limit(1, ["item"], ...patterns)]).ok);
});

test("limit/findings on schemas and limits are reported together", () => {
  const bad = must(OperatorSchema.create({ name: "Bad", addList: [fact("lit", "?stray")] }));
  const errors = unwrapErrors([limit(1, ["item"], fact("handEmpty"))], [bad]);
  assert.deepEqual(
    errors.map((e) => e.kind),
    ["unboundEffectVariable", "limitKeyNotInPattern"],
  );
});
