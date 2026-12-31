// The `domain-language` spec's "Loaded document plans": a text describing the firewood domain,
// loaded and handed to the planner, plans exactly as the same domain built through the API.

import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { State } from "../../src/fact_store/mod.ts";
import { load } from "../../src/language/mod.ts";
import {
  ActionCost,
  Cost,
  Goal,
  OperatorSchema,
  type Plan,
  PlannerOptions,
  plan as planDefault,
  SchemaSet,
} from "../../src/planner/mod.ts";
import { Constant, GroundFact } from "../../src/unification/mod.ts";
import { c, fact, unwrap, v, planBackward as plan, backwardInit } from "../helpers.ts";
import { readPlant } from "./conformance.ts";

/** The firewood domain in the language: the `firewood` conformance case's text. */
const FIREWOOD = `axeAvailable.
mature(birch7).
mature(oak3).

operator GetAxe cost 2
    needs axeAvailable
    adds hasAxe.

operator ChopLog(?tree) cost 4
    needs mature(?tree), hasAxe
    adds log(?tree), felled(?tree)
    drops mature(?tree).

operator MakeFirewood(?log)
    needs log(?log)
    adds hasFirewood.

?- hasFirewood.
`;

const staticCost = (value: number): ActionCost => ActionCost.static(unwrap(Cost.create(value)));

/** The same domain, built through the API. */
function apiDomain(): { state: State; schemas: SchemaSet; goal: Goal } {
  const state = State.fromFacts([
    unwrap(GroundFact.create("axeAvailable", [])),
    unwrap(GroundFact.create("mature", [c("birch7")])),
    unwrap(GroundFact.create("mature", [c("oak3")])),
  ]);
  const schemas = unwrap(
    SchemaSet.create([
      unwrap(
        OperatorSchema.create({
          name: "GetAxe",
          preconditions: [fact("axeAvailable")],
          addList: [fact("hasAxe")],
          cost: staticCost(2),
        }),
      ),
      unwrap(
        OperatorSchema.create({
          name: "ChopLog",
          parameters: [v("tree")],
          preconditions: [fact("mature", v("tree")), fact("hasAxe")],
          addList: [fact("log", v("tree")), fact("felled", v("tree"))],
          deleteList: [fact("mature", v("tree"))],
          cost: staticCost(4),
        }),
      ),
      unwrap(
        OperatorSchema.create({
          name: "MakeFirewood",
          parameters: [v("log")],
          preconditions: [fact("log", v("log"))],
          addList: [fact("hasFirewood")],
        }),
      ),
    ]),
  );
  return { state, schemas, goal: Goal.of([fact("hasFirewood")]) };
}

function planned(outcome: ReturnType<typeof plan>): Plan {
  if (outcome.kind !== "success") assert.fail(`planning failed: ${outcome.failureKind}`);
  return outcome.plan;
}

test("loaded-document-plans/the text is the firewood conformance case", () => {
  const dirname = import.meta.dirname ?? ".";
  const source = readPlant(resolve(dirname, "../../../fixtures/language/load/firewood.plant"));
  assert.equal(source, FIREWOOD);
  assert.equal(
    readFileSync(resolve(dirname, "../../../fixtures/language/load/firewood.plant"), "utf8"),
    FIREWOOD,
  );
});

test("loaded-document-plans/a loaded document plans like the API-built domain", () => {
  const result = load(FIREWOOD);
  assert.ok(result.ok, String(!result.ok && result.error));
  const document = result.value;
  const { state, schemas, goal } = apiDomain();
  assert.ok(document.state.equals(state));
  assert.equal(document.schemas.schemas.length, schemas.schemas.length);
  document.schemas.schemas.forEach((schema, i) => {
    assert.ok(schema.equals(schemas.schemas[i]), schema.name);
    const [mine, theirs] = [schema.cost, schemas.schemas[i].cost];
    assert.ok(mine.kind === "static" && theirs.kind === "static" && mine.cost.equals(theirs.cost));
  });
  assert.ok(document.goals[0].goal.equals(goal));

  // Both trees are equally cheap to chop. Without a candidate ordering the planner tries matching
  // facts in the canonical condition order, so both runs would chop `birch7` anyway. Ordering
  // candidates by their rendering states that choice in the test and gives the same tree.
  const options = unwrap(
    PlannerOptions.create(
      backwardInit({
        candidateOrdering: (a: GroundFact, b: GroundFact): number =>
          String(a) < String(b) ? -1 : String(a) > String(b) ? 1 : 0,
      }),
    ),
  );
  const fromText = planned(plan(document.state, document.schemas, document.goals[0].goal, options));
  const fromApi = planned(plan(state, schemas, goal, options));
  assert.ok(fromText.equals(fromApi), `${fromText} is not ${fromApi}`);
  assert.equal(fromText.totalCost.value, 7);
  assert.deepEqual(
    fromText.steps.map((step) => step.schemaName),
    ["GetAxe", "ChopLog", "MakeFirewood"],
  );
  assert.equal(String(fromText.steps[1].arguments[0]), "birch7");
});

test("loaded-document-plans/without an ordering the plan still has the same shape and cost", () => {
  const result = load(FIREWOOD);
  assert.ok(result.ok);
  const document = result.value;
  const found = planned(plan(document.state, document.schemas, document.goals[0].goal));
  assert.equal(found.totalCost.value, 7);
  assert.deepEqual(
    found.steps.map((step) => step.schemaName),
    ["GetAxe", "ChopLog", "MakeFirewood"],
  );
  // The canonical condition order tries `mature(birch7)` before `mature(oak3)`.
  assert.equal(String(found.steps[1].arguments[0]), "birch7");
});

/**
 * The worked example of `docs/guide/tutorials/06-numbers.md`. The .NET example
 * `Planter.Examples.Skirmish` and a Rust test plan the same text.
 */
const SKIRMISH = `ammo(2).
at(door).
hp(goblin, 8).
path(door, yard).
sees(yard, goblin).

operator Go(?to) cost 2
    needs at(?from), path(?from, ?to)
    adds at(?to)
    drops at(?from).

operator Shoot(?e)
    needs at(?p), sees(?p, ?e), hp(?e, ?h), ammo(?a), ?h > 0, ?a >= 1
    adds hp(?e, ?h - 3), ammo(?a - 1)
    drops hp(?e, ?h), ammo(?a).

operator Reload cost 2
    needs ammo(?a), ?a < 2
    adds ammo(?a + 1)
    drops ammo(?a).

goblinDown ?- hp(goblin, ?h), ?h <= 0.
`;

test("loaded-document-plans/the guide's example of numbers gives the plan it shows", () => {
  const { state, schemas, goals } = unwrap(load(SKIRMISH));
  const found = planned(planDefault(state, schemas, goals[0].goal));
  assert.equal(String(found), "Go(yard) → Shoot(goblin) → Reload → Shoot(goblin) → Shoot(goblin)");
  assert.equal(found.totalCost.value, 7);

  // With one health less, the first shot no longer fits.
  const hp = (value: bigint): GroundFact =>
    unwrap(GroundFact.create("hp", [c("goblin"), Constant.long(value)]));
  const validity = found.validate(state.remove(hp(8n)).add(hp(7n)));
  assert.ok(validity.kind === "preconditionsNotMet");
  assert.equal(validity.firstFailingStep, 1);
  assert.deepEqual(validity.missing.map(String), ["hp(goblin, 8)"]);

  const refused = plan(state, schemas, goals[0].goal);
  assert.ok(refused.kind === "failure");
  assert.equal(
    String(refused.refusal),
    "strategy 'backward', operator 'Shoot': it compares or computes numbers",
  );
});
