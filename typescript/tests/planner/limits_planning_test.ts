// How a planning call uses the limits a model states, and how it reports one that is false (planner
// design "Limits"; ADR-0017). The two breach tests and registration are covered in `limit_test.ts`.

import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/state.ts";
import { Goal } from "../../src/planner/goal.ts";
import { Limit } from "../../src/planner/limit.ts";
import { PlannerOptions, type PlannerOptionsInit } from "../../src/planner/options.ts";
import { plan, type PlanningFailure, type PlanningOutcome } from "../../src/planner/planner.ts";
import { SchemaSet } from "../../src/planner/schema_set.ts";
import type { SearchCandidate, SearchEvent } from "../../src/planner/search_event.ts";
import { PlanningStrategy } from "../../src/planner/strategy.ts";
import { Fact } from "../../src/unification/fact.ts";
import { Constant, Variable } from "../../src/unification/term.ts";
import type { Scenario } from "../corpus/model.ts";
import { loadScenarioStr } from "../corpus/validate.ts";

function must<T>(result: { ok: true; value: T } | { ok: false; error: unknown }): T {
  if (!result.ok) throw new Error(`unexpected error: ${String(result.error)}`);
  return result.value;
}

const MOVE = `{ "name": "Move", "parameters": ["?from", "?to"],
    "preconditions": ["at(robot, ?from)", "door(?from, ?to)"],
    "add": ["at(robot, ?to)"], "delete": ["at(robot, ?from)"] }`;

const TAKE = `{ "name": "Take", "parameters": ["?item"],
    "preconditions": ["onTable(?item)"],
    "add": ["holding(?item)"], "delete": ["onTable(?item)"] }`;

const LOOK = `{ "name": "Look", "preconditions": ["at(robot, lab)"], "add": ["seen"] }`;

function world(facts: string, schemas: string, goal: string): Scenario {
  const json = `{ "name": "world", "description": "d", "facts": [${facts}], "schemas": [${schemas}],
      "goal": [${goal}], "options": { "strategy": "backward" },
      "expect": { "kind": "plan", "length": 1 } }`;
  return must(loadScenarioStr("world.json", "world", json));
}

const rooms = (facts: string, goal: string): Scenario =>
  world(`"door(hall, lab)", "door(lab, hall)", "door(hall, office)", ${facts}`, MOVE, goal);

// `?name` is a variable and anything else a string.
const fact = (functor: string, ...args: string[]): Fact =>
  must(
    Fact.create(
      functor,
      args.map((arg) =>
        arg.startsWith("?") ? must(Variable.create(arg.slice(1))) : must(Constant.string(arg)),
      ),
    ),
  );

const onePlace = Limit.of(1, [], [fact("at", "robot", "?place")]);
const hands = (count: number): Limit => Limit.of(count, [], [fact("holding", "?item")]);

const options = (init: PlannerOptionsInit = {}): PlannerOptions =>
  must(PlannerOptions.create(init));
const backward = (init: PlannerOptionsInit = {}): PlannerOptions =>
  options({ ...init, strategy: PlanningStrategy.backward() });
const forwards: ReadonlyArray<PlanningStrategy> = [
  PlanningStrategy.forward,
  PlanningStrategy.forwardFast,
];
const strategies: ReadonlyArray<PlanningStrategy> = [...forwards, PlanningStrategy.backward()];
const each = strategies.map((strategy) => options({ strategy }));

function run(w: Scenario, limits: Limit[], o: PlannerOptions): PlanningOutcome {
  const schemas = must(SchemaSet.create(w.schemas, limits));
  return plan(State.fromFacts(w.initialFacts), schemas, Goal.of(w.goal), o);
}

function failed(outcome: PlanningOutcome): PlanningFailure {
  assert.ok(outcome.kind === "failure", "expected a failure");
  return outcome;
}

const stepsOf = (outcome: PlanningOutcome): number => {
  assert.ok(outcome.kind === "success", "expected a plan");
  return outcome.plan.steps.length;
};

function recording(init: PlannerOptionsInit = {}): [PlannerOptions, SearchEvent[]] {
  const events: SearchEvent[] = [];
  return [backward({ ...init, observer: (event: SearchEvent) => events.push(event) }), events];
}

test("limits/a goal that breaks a limit is impossible with no search", () => {
  const w = rooms(`"at(robot, hall)"`, `"at(robot, lab)", "at(robot, office)"`);
  for (const strategy of strategies) {
    const events: SearchEvent[] = [];
    const o = options({ strategy, observer: (event: SearchEvent) => events.push(event) });
    const failure = failed(run(w, [hands(1), onePlace], o));
    assert.equal(failure.failureKind, "searchExhausted");
    assert.ok(failure.impossibleBy?.equals(onePlace));
    assert.equal(failure.breach, undefined);
    assert.equal(failure.diagnostics.nodesExpanded, 0);
    assert.equal(failure.diagnostics.nodesCreated, 0);
    assert.deepEqual(failure.diagnostics.closestGoalSet.map(String), [
      "at(robot, lab)",
      "at(robot, office)",
    ]);
    assert.deepEqual(events, []);
    assert.match(String(failure), /\[the goal breaks 'limit 1 at\(robot, \?place\)'\]$/);
  }
});

test("limits/an exhausted search names no limit", () => {
  const w = rooms(`"at(robot, hall)"`, `"at(robot, moon)"`);
  const failure = failed(run(w, [onePlace], options()));
  assert.equal(failure.failureKind, "searchExhausted");
  assert.equal(failure.impossibleBy, undefined);
});

test("limits/a goal whose conditions could be one fact is searched", () => {
  const w = rooms(
    `"at(cart, hall)", "door(cellar, lab)", "at(robot, cellar)"`,
    `"at(robot, ?x)", "at(robot, ?y)", "door(?x, office)"`,
  );
  for (const o of each) assert.equal(stepsOf(run(w, [onePlace], o)), 2);
});

test("limits/start facts that break a limit are reported even if the goal holds", () => {
  const w = rooms(`"at(robot, lab)", "at(robot, hall)"`, `"at(robot, hall)"`);
  for (const o of each) {
    assert.equal(stepsOf(run(w, [], o)), 0);
    const failure = failed(run(w, [hands(1), onePlace], o));
    assert.equal(failure.failureKind, "limitBroken");
    assert.equal(failure.diagnostics.nodesCreated, 0);
    const breach = failure.breach;
    assert.ok(breach?.limit.equals(onePlace));
    assert.equal(breach?.stepIndex, undefined);
    assert.equal(breach?.step, undefined);
    assert.deepEqual(breach?.facts.map(String), ["at(robot, hall)", "at(robot, lab)"]);
    assert.match(String(failure), /is broken by .* in the start facts\]$/);
    assert.ok(Object.isFrozen(breach) && Object.isFrozen(breach?.facts));
  }
});

test("limits/a plan that breaks a limit is not returned", () => {
  const w = world(
    `"onTable(cup)", "onTable(plate)"`,
    `${TAKE}, { "name": "Serve", "preconditions": ["holding(cup)", "holding(plate)"],
                "add": ["served"] }`,
    `"served"`,
  );
  for (const o of each) {
    assert.equal(stepsOf(run(w, [], o)), 3);
    assert.equal(stepsOf(run(w, [hands(2)], o)), 3);
  }
  for (const strategy of forwards) {
    const failure = failed(run(w, [hands(1)], options({ strategy })));
    assert.equal(failure.failureKind, "limitBroken");
    assert.ok(failure.breach?.limit.equals(hands(1)));
    assert.equal(failure.breach?.stepIndex, 1);
    assert.equal(failure.breach?.step?.schemaName, "Take");
    assert.deepEqual(failure.breach?.facts.map(String), ["holding(cup)", "holding(plate)"]);
    assert.ok(failure.diagnostics.nodesExpanded > 0);
    assert.match(String(failure), /after step 2, Take\(/);
  }
  // Backward regression believes the limit, so it finds no plan to check.
  assert.equal(failed(run(w, [hands(1)], backward())).failureKind, "searchExhausted");
});

test("limits/a goal can ask for as many facts as a limit allows", () => {
  const table = `"onTable(a)", "onTable(b)", "onTable(c)"`;
  const two = world(table, TAKE, `"holding(a)", "holding(b)"`);
  const three = world(table, TAKE, `"holding(a)", "holding(b)", "holding(c)"`);
  for (const o of each) {
    assert.equal(stepsOf(run(two, [hands(2)], o)), 2);
    assert.ok(failed(run(three, [hands(2)], o)).impossibleBy?.equals(hands(2)));
  }
});

// The strategy would refuse this model, and the goal is impossible whatever the strategy.
test("limits/an impossible goal is reported before a refused model", () => {
  const jump = `{ "name": "Jump", "parameters": ["?to"], "add": ["at(robot, ?to)"] }`;
  const w = world(`"at(robot, hall)"`, jump, `"at(robot, lab)", "at(robot, office)"`);
  assert.equal(failed(run(w, [], options())).failureKind, "strategyCannotHandleModel");
  assert.ok(failed(run(w, [onePlace], options())).impossibleBy?.equals(onePlace));
});

interface LimitRejection {
  readonly node: number;
  readonly candidate: SearchCandidate;
  readonly conditions: string[];
}

function limitRejections(events: ReadonlyArray<SearchEvent>): LimitRejection[] {
  return events.flatMap((event) => {
    if (event.kind !== "candidateRejected" || event.reason.kind !== "breaksLimit") return [];
    assert.ok(event.reason.limit.equals(onePlace));
    assert.ok(Object.isFrozen(event.reason.conditions));
    return [
      {
        node: event.node,
        candidate: event.candidate,
        conditions: event.reason.conditions.map(String),
      },
    ];
  });
}

const HALL_AND_LAB = ["at(robot, hall)", "at(robot, lab)"];

// `Look` needs the robot in the lab, and the goal needs it in the hall at the same time.
test("limits/backward drops a candidate that breaks a limit", () => {
  const plain = rooms(`"at(robot, hall)"`, `"seen", "at(robot, hall)"`);
  const w = { ...plain, schemas: [...plain.schemas, ...world("", LOOK, `"seen"`).schemas] };
  const [o, events] = recording();
  const outcome = run(w, [onePlace], o);
  assert.ok(outcome.kind === "success");
  assert.equal(outcome.plan.steps.length, 3);
  assert.equal(outcome.plan.validate(State.fromFacts(w.initialFacts)).kind, "valid");
  assert.ok(
    limitRejections(events).some(
      ({ candidate, conditions }) =>
        candidate.kind === "operator" &&
        candidate.operatorName === "Look" &&
        String(conditions) === String(HALL_AND_LAB),
    ),
  );
  const created = events.filter((event) => event.kind === "nodeCreated").length;
  assert.equal(created, outcome.diagnostics.nodesCreated);
});

// The robot's start place is matched first. The candidate that needs it elsewhere at the same time
// is dropped only because matched conditions count as well as open ones.
test("limits/a condition already matched to a start fact counts", () => {
  const look = `{ "name": "Look", "parameters": ["?x"],
                  "preconditions": ["at(robot, lab)", "lit(?x)"], "add": ["seen"] }`;
  const w = world(
    `"at(robot, hall)", "lit(lamp)", "lit(torch)"`,
    look,
    `"at(robot, hall)", "seen"`,
  );
  const [o, events] = recording();
  assert.equal(failed(run(w, [onePlace], o)).failureKind, "searchExhausted");
  const matched = events.find(
    (event) => event.kind === "nodeCreated" && String(event.open) === "seen",
  );
  assert.ok(matched?.kind === "nodeCreated", "a node with the place matched and `seen` open");
  assert.ok(
    limitRejections(events).some(
      ({ node, conditions }) =>
        node === matched.node && String(conditions) === String(HALL_AND_LAB),
    ),
  );
});

// A match of a condition to a start fact binds a variable that then breaks the limit.
test("limits/backward drops a match that breaks a limit", () => {
  // `here` has the fewest candidates, so it is matched first and binds `?x` to the hall.
  const w = world(
    `"here(hall)", "at(robot, hall)", "at(cart, lab)", "at(cart, office)"`,
    "",
    `"at(robot, ?x)", "at(robot, lab)", "here(?x)"`,
  );
  const [o, events] = recording();
  assert.equal(failed(run(w, [onePlace], o)).failureKind, "searchExhausted");
  const [rejection] = limitRejections(events);
  assert.equal(rejection?.candidate.kind, "fact");
  assert.deepEqual(rejection?.conditions, HALL_AND_LAB);
});

// The plan-length limit would reject the same candidate, and comes later.
test("limits/a broken limit is reported before the plan-length limit", () => {
  const w = world(`"at(robot, hall)"`, LOOK, `"at(robot, hall)", "seen"`);
  const [o, events] = recording({ maxPlanLength: 0 });
  const failure = failed(run(w, [onePlace], o));
  assert.ok(!failure.diagnostics.planLengthBoundPruned);
  assert.notEqual(limitRejections(events).length, 0);

  const plain = failed(run(w, [], backward({ maxPlanLength: 0 })));
  assert.ok(plain.diagnostics.planLengthBoundPruned);
});
