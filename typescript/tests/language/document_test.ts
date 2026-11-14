// The document value (`docs/designs/language.md`, "The Document"): construction enforces the
// goal-naming rule, and equality compares states, schemas with their costs, and named goals.

import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/mod.ts";
import { Document, DocumentError, NamedGoal } from "../../src/language/mod.ts";
import { ActionCost, Cost, Goal, OperatorSchema, SchemaSet } from "../../src/planner/mod.ts";
import { GroundFact } from "../../src/unification/mod.ts";
import { fact, unwrap } from "../helpers.ts";

const goal = (functor: string): Goal => Goal.of([fact(functor)]);
const named = (name: string, functor: string): NamedGoal =>
  unwrap(NamedGoal.named(name, goal(functor)));
const noSchemas = (): SchemaSet => unwrap(SchemaSet.create([]));

function wait(cost?: ActionCost): OperatorSchema {
  return unwrap(OperatorSchema.create({ name: "Wait", addList: [fact("rested")], cost }));
}

function document(facts: string[], schemas: OperatorSchema[], goals: NamedGoal[]): Document {
  return unwrap(
    Document.create(
      State.fromFacts(facts.map((f) => unwrap(GroundFact.create(f, [])))),
      unwrap(SchemaSet.create(schemas)),
      goals,
    ),
  );
}

test("document/one anonymous goal is allowed", () => {
  const created = unwrap(
    Document.create(State.empty(), noSchemas(), [NamedGoal.anonymous(goal("hasFirewood"))]),
  );
  assert.equal(created.goals.length, 1);
  assert.equal(created.goals[0].name, undefined);
});

test("document/goals default to none", () => {
  assert.equal(unwrap(Document.create(State.empty(), noSchemas())).goals.length, 0);
});

test("document/an anonymous goal among several is rejected", () => {
  const created = Document.create(State.empty(), noSchemas(), [
    named("warm", "hasFirewood"),
    NamedGoal.anonymous(goal("hasAxe")),
  ]);
  assert.ok(!created.ok);
  assert.ok(created.error instanceof DocumentError);
  assert.equal(created.error.kind, "unnamedGoal");
  assert.equal(created.error.index, 1);
  assert.equal(created.error.name, undefined);
});

test("document/a repeated goal name is rejected", () => {
  const created = Document.create(State.empty(), noSchemas(), [
    named("warm", "hasFirewood"),
    named("warm", "hasAxe"),
  ]);
  assert.ok(!created.ok);
  assert.equal(created.error.kind, "duplicateGoalName");
  assert.equal(created.error.index, 1);
  assert.equal(created.error.name, "warm");
  assert.match(String(created.error), /warm/);
});

test("document/the first violation in goal order is reported", () => {
  const created = Document.create(State.empty(), noSchemas(), [
    named("warm", "a"),
    named("warm", "b"),
    NamedGoal.anonymous(goal("c")),
  ]);
  assert.ok(!created.ok);
  assert.deepEqual([created.error.kind, created.error.index], ["duplicateGoalName", 1]);
});

test("document/a goal name must not be blank", () => {
  const blank = NamedGoal.named(" \t", goal("a"));
  assert.ok(!blank.ok);
  assert.equal(blank.error.kind, "emptySymbol");
});

test("document/create copies the goals it is given", () => {
  const goals = [named("warm", "hasFirewood")];
  const created = unwrap(Document.create(State.empty(), noSchemas(), goals));
  goals.push(named("home", "atHome"));
  assert.equal(created.goals.length, 1);
});

test("document/documents compare structurally", () => {
  const build = (fact: string): Document => document([fact], [wait()], [named("warm", "a")]);
  assert.ok(build("axeAvailable").equals(build("axeAvailable")));
  assert.ok(!build("axeAvailable").equals(build("ready")));
  assert.ok(
    !document([], [], [named("warm", "a")]).equals(document([], [], [named("home", "a")])),
    "goal names are compared",
  );
  assert.ok(
    !document([], [], [named("warm", "a")]).equals(document([], [], [named("warm", "b")])),
    "goals are compared",
  );
  assert.ok(!document([], [wait()], []).equals(document([], [], [])), "schemas are compared");
});

test("document/two documents differing only in one operator's static cost are unequal", () => {
  const cost = (value: number): ActionCost => ActionCost.static(unwrap(Cost.create(value)));
  assert.ok(document([], [wait(cost(2))], []).equals(document([], [wait(cost(2))], [])));
  assert.ok(!document([], [wait(cost(2))], []).equals(document([], [wait(cost(3))], [])));
  // The default cost is the static cost 1.
  assert.ok(document([], [wait()], []).equals(document([], [wait(cost(1))], [])));
});

test("document/a host-computed cost is equal only to the same function", () => {
  const evaluate = (): Cost => Cost.ZERO;
  const host = ActionCost.computed(evaluate);
  assert.ok(document([], [wait(host)], []).equals(document([], [wait(host)], [])));
  assert.ok(
    document([], [wait(host)], []).equals(document([], [wait(ActionCost.computed(evaluate))], [])),
  );
  assert.ok(
    !document([], [wait(host)], []).equals(
      document([], [wait(ActionCost.computed((): Cost => Cost.ZERO))], []),
    ),
  );
  assert.ok(
    !document([], [wait(host)], []).equals(document([], [wait(ActionCost.static(Cost.ZERO))], [])),
  );
});
