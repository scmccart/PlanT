// Unit tests of forward progression, and a comparison with an exhaustive search on generated
// worlds. The scenario corpus pins the plans and counts that every port shares.

import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/mod.ts";
import { compareEntries, type Entry, planForward } from "../../src/planner/forward/search.ts";
import type { Estimate } from "../../src/planner/forward/estimate.ts";
import { MinHeap } from "../../src/planner/forward/heap.ts";
import {
  ActionCost,
  Cost,
  Goal,
  Limit,
  OperatorSchema,
  plan,
  PlannerOptions,
  type PlannerOptionsInit,
  type PlanningFailure,
  type PlanningOutcome,
  PlanningStrategy,
  SchemaSet,
  StepArguments,
} from "../../src/planner/mod.ts";
import { plainAdds } from "../../src/planner/schema.ts";
import {
  type Fact,
  type GroundFact,
  isVariable,
  Substitution,
  type Term,
} from "../../src/unification/mod.ts";
import { c, fact, unwrap, v } from "../helpers.ts";

// --- a small notation: "at(?x) path(?x,?y)", with no space inside a fact ---

const term = (text: string): Term => (text.startsWith("?") ? v(text.slice(1)) : c(text));

function facts(text: string): Fact[] {
  return text
    .split(" ")
    .filter((part) => part !== "")
    .map((part) => {
      const open = part.indexOf("(");
      if (open < 0) return fact(part);
      const args = part.slice(open + 1, -1).split(",");
      return fact(part.slice(0, open), ...args.map(term));
    });
}

function ground(source: Fact): GroundFact {
  const made = source.toGround();
  assert.ok(made !== undefined, `${source} is not ground`);
  return made;
}

const state = (text: string): State => State.fromFacts(facts(text).map(ground));

/** `count` facts about as many objects: "tree(t0) tree(t1)". */
const many = (functor: string, count: number): string =>
  Array.from({ length: count }, (_, i) => `${functor}(${functor[0]}${i})`).join(" ");

const cost = (value: number): Cost => unwrap(Cost.create(value));

type Price = number | ((args: StepArguments, start: State) => number);

/** An operator from its head, "Move ?x ?y", and its three fact lists. */
function op(
  head: string,
  needs: string,
  adds: string,
  deletes: string,
  price: Price,
): OperatorSchema {
  const [name, ...parameters] = head.split(" ").filter((part) => part !== "");
  return unwrap(
    OperatorSchema.create({
      name,
      parameters: parameters.map((p) => v(p.slice(1))),
      preconditions: facts(needs),
      addList: facts(adds),
      deleteList: facts(deletes),
      cost:
        typeof price === "number"
          ? ActionCost.static(cost(price))
          : ActionCost.computed((args, start) => cost(price(args, start))),
    }),
  );
}

interface World {
  readonly start: State;
  readonly schemas: SchemaSet;
  readonly goal: Goal;
}

const world = (start: string, operators: OperatorSchema[], goal: string): World => ({
  start: state(start),
  schemas: unwrap(SchemaSet.create(operators)),
  goal: Goal.of(facts(goal)),
});

const options = (init: PlannerOptionsInit): PlannerOptions => unwrap(PlannerOptions.create(init));

const forward = (init: PlannerOptionsInit = {}): PlannerOptions =>
  options({ strategy: PlanningStrategy.forward, ...init });

const forwardFast = (init: PlannerOptionsInit = {}): PlannerOptions =>
  options({ strategy: PlanningStrategy.forwardFast, ...init });

const run = (w: World, o: PlannerOptions): PlanningOutcome => plan(w.start, w.schemas, w.goal, o);

function steps(outcome: PlanningOutcome): string[] {
  assert.ok(outcome.kind === "success", "expected a plan");
  return outcome.plan.steps.map((step) =>
    [step.schemaName, ...step.arguments.map(String)].join(" "),
  );
}

function totalCost(outcome: PlanningOutcome): number {
  assert.ok(outcome.kind === "success", "expected a plan");
  return outcome.plan.totalCost.value;
}

function failure(outcome: PlanningOutcome): PlanningFailure {
  assert.ok(outcome.kind === "failure", "expected a failure");
  return outcome;
}

/** Nodes expanded, then nodes created. */
const counts = (outcome: PlanningOutcome): [number, number] => [
  outcome.diagnostics.nodesExpanded,
  outcome.diagnostics.nodesCreated,
];

const closest = (outcome: PlanningOutcome): string[] =>
  outcome.diagnostics.closestGoalSet.map(String);

const moveOp = (): OperatorSchema => op("Move ?x ?y", "at(?x) path(?x,?y)", "at(?y)", "at(?x)", 1);

/** Three rooms in a row, both ways: four moves can apply. */
const rooms = (goal: string): World =>
  world("at(a) path(a,b) path(b,a) path(b,c) path(c,b)", [moveOp()], goal);

// --- setup ---

test("forward/the step limit holds at the exact count and trips one below", () => {
  const w = rooms("at(c)");
  const enough = run(w, forward({ maxGroundSteps: 4 }));
  assert.deepEqual(steps(enough), ["Move a b", "Move b c"]);
  assert.equal(enough.diagnostics.groundSteps, 4);

  const short = run(w, forward({ maxGroundSteps: 3 }));
  assert.equal(failure(short).failureKind, "groundStepLimitReached");
  assert.deepEqual(counts(short), [0, 0]);
  assert.equal(short.diagnostics.groundSteps, 3);
  assert.deepEqual(closest(short), ["at(c)"]);
});

test("forward/the default step limit stops a million combinations", () => {
  const take = op("Take ?a ?b ?c", "item(?a) item(?b) item(?c)", "taken(?a,?b,?c)", "", 1);
  const outcome = run(world(many("item", 100), [take], "taken(i1,i2,i3)"), forward());
  assert.equal(failure(outcome).failureKind, "groundStepLimitReached");
  assert.equal(outcome.diagnostics.groundSteps, 500_000);
});

test("forward/the step limit has no effect on backward", () => {
  const backward = options({ strategy: PlanningStrategy.backward(), maxGroundSteps: 0 });
  const outcome = run(rooms("at(c)"), backward);
  assert.equal(steps(outcome).length, 2);
  assert.equal(outcome.diagnostics.groundSteps, 0);
});

test("forward/a goal no step can reach creates no node", () => {
  const outcome = run(rooms("at(moon)"), forward());
  assert.equal(failure(outcome).failureKind, "searchExhausted");
  assert.deepEqual(counts(outcome), [0, 0]);
  assert.equal(outcome.diagnostics.groundSteps, 4);
});

test("forward/a goal that holds needs no setup and no check of the model", () => {
  const teleport = op("Teleport ?to", "", "at(?to)", "", 1);
  const outcome = run(world("at(a)", [teleport], "at(?x)"), forward());
  assert.deepEqual(steps(outcome), []);
  assert.deepEqual(counts(outcome), [0, 0]);
  assert.equal(outcome.diagnostics.groundSteps, 0);
});

test("forward/a parameter no precondition binds is refused, naming the first", () => {
  const w = world(
    "at(a)",
    [
      op("Wait", "at(a)", "rested", "", 1),
      op("Send ?x ?to ?by", "at(?x)", "sent(?x,?to,?by)", "", 1),
      op("Teleport ?to", "", "at(?to)", "", 1),
    ],
    "sent(a,b,c)",
  );
  for (const o of [forward(), forwardFast()]) {
    const outcome = run(w, o);
    const found = failure(outcome);
    assert.equal(found.failureKind, "strategyCannotHandleModel");
    const refusal = found.refusal;
    assert.ok(refusal !== undefined, "a refusal says why");
    assert.equal(refusal.strategy, o.strategy.kind);
    assert.equal(refusal.operator, "Send");
    assert.deepEqual(refusal.reason, { kind: "unboundParameter", parameter: v("to") });
    assert.equal(
      String(refusal),
      `strategy '${o.strategy.kind}', operator 'Send': no precondition binds parameter '?to'`,
    );
    assert.deepEqual(counts(outcome), [0, 0]);
    assert.equal(outcome.diagnostics.groundSteps, 0);
  }
});

/** A clock that moves one millisecond at each reading, and can cancel at one of them. */
function tickingClock(cancel?: { at: number; controller: AbortController }): {
  now: () => number;
  readings: () => number;
} {
  let readings = 0;
  return {
    now: (): number => {
      const reading = readings++;
      if (cancel !== undefined && reading >= cancel.at) cancel.controller.abort();
      return reading;
    },
    readings: (): number => readings,
  };
}

/** Setup examines ten thousand pairs of items, and the search needs one step. */
const pairsWorld = (): World =>
  world(
    many("item", 100),
    [op("Pair ?a ?b", "item(?a) item(?b)", "pair(?a,?b)", "", 1)],
    "pair(i0,i1)",
  );

test("forward/setup checks cancellation and the timeout at each candidate fact", () => {
  const controller = new AbortController();
  const clock = tickingClock({ at: 500, controller });
  const cancelled = run(
    pairsWorld(),
    forward({ timeoutMs: 86_400_000, signal: controller.signal, clock: clock.now }),
  );
  assert.equal(failure(cancelled).failureKind, "cancelled");
  assert.deepEqual(counts(cancelled), [0, 0]);
  // One check a candidate: the call ends within the few hundred that came before.
  const held = cancelled.diagnostics.groundSteps;
  assert.ok(held >= 1 && held < 500, String(held));

  const late = run(pairsWorld(), forward({ timeoutMs: 500, clock: tickingClock().now }));
  assert.equal(failure(late).failureKind, "timeoutReached");
  assert.deepEqual(counts(late), [0, 0]);
});

/**
 * Each goal condition is matched in the state that `Open` leaves, and no binding matches them all:
 * `left` and `right` name different items. Finding that out takes over eleven thousand tries, in
 * one goal test.
 */
const tangledGoalWorld = (): World =>
  world(
    `shut left(i0) right(i1) ${many("item", 10)}`,
    [op("Open", "shut", "open", "shut", 1)],
    "open item(?a) item(?b) item(?c) item(?d) left(?a) right(?a)",
  );

test("forward/a goal test checks cancellation and the timeout at each match", () => {
  // Without a limit, the goal test ends and the search goes on to exhaust the world.
  const clock = tickingClock();
  const whole = run(tangledGoalWorld(), forward({ timeoutMs: 86_400_000, clock: clock.now }));
  assert.equal(failure(whole).failureKind, "searchExhausted");
  assert.ok(clock.readings() > 11_000);

  const late = run(tangledGoalWorld(), forward({ timeoutMs: 5_000, clock: tickingClock().now }));
  assert.equal(failure(late).failureKind, "timeoutReached");
  assert.deepEqual(counts(late), [1, 2]);

  const controller = new AbortController();
  const cancelling = tickingClock({ at: 5_000, controller });
  const cancelled = run(
    tangledGoalWorld(),
    forward({ timeoutMs: 86_400_000, signal: controller.signal, clock: cancelling.now }),
  );
  assert.equal(failure(cancelled).failureKind, "cancelled");
  assert.deepEqual(counts(cancelled), [1, 2]);
});

test("forward/default options plan as forward does", () => {
  const w = world("shut", [op("Open", "shut", "open", "shut", 1)], "open");
  const byDefault = run(w, unwrap(PlannerOptions.create({})));
  const named = run(w, forward());
  assert.deepEqual(steps(byDefault), ["Open"]);
  assert.deepEqual(counts(byDefault), counts(named));
  assert.equal(byDefault.diagnostics.groundSteps, 1);
});

test("forward/a cost function that cancels ends setup before the next price", () => {
  const controller = new AbortController();
  let calls = 0;
  const chop = op("Chop ?t", "tree(?t)", "log", "", () => {
    calls++;
    controller.abort();
    return 1;
  });
  const outcome = run(
    world("tree(a) tree(b)", [chop], "log"),
    forward({ signal: controller.signal }),
  );
  assert.equal(failure(outcome).failureKind, "cancelled");
  assert.deepEqual(counts(outcome), [0, 0]);
  assert.equal(calls, 1);
});

test("forward/a cost function is called once for each kept step, in step order", () => {
  const calls: string[] = [];
  const chop = op("Chop ?t", "tree(?t)", "log", "", (args, start) => {
    assert.equal([...start.facts()].length, 4);
    const tree = args.get("t");
    assert.ok(tree.kind === "known");
    calls.push(String(tree.value));
    return 1;
  });
  // The goal has no use for a pebble, so `Kick` is dropped and never priced.
  const kick = op("Kick ?p", "pebble(?p)", "kicked(?p)", "", () => {
    throw new Error("a dropped step was priced");
  });
  const outcome = run(world("tree(c) tree(a) pebble(p) tree(b)", [chop, kick], "log"), forward());
  assert.deepEqual(steps(outcome), ["Chop a"]);
  assert.deepEqual(calls, ["a", "b", "c"]);
  assert.equal(outcome.diagnostics.groundSteps, 4);
});

// --- the search ---

test("forward/queue entries leave by total, then estimate, then newest", () => {
  const queue = new MinHeap<Entry>(compareEntries);
  const entries = [
    [5, 3],
    [4, 4],
    [4, 2],
    [4, 2],
    [6, 0],
  ];
  entries.forEach(([f, h], node) => {
    queue.push({ f, h, node });
  });
  const order: number[] = [];
  for (let entry = queue.pop(); entry !== undefined; entry = queue.pop()) order.push(entry.node);
  assert.deepEqual(order, [3, 2, 1, 0, 4]);
});

test("forward/an impossible goal in a cycle expands each state once", () => {
  // Never two places at once, though each on its own can be reached.
  const outcome = run(rooms("at(a) at(c)"), forward());
  assert.equal(failure(outcome).failureKind, "searchExhausted");
  assert.equal(outcome.diagnostics.nodesExpanded, 3);
  assert.equal(outcome.diagnostics.planLengthBoundPruned, false);
});

test("forward/a dead end counts as created only", () => {
  // Burning the only log leaves nothing to build with, even when deletes are ignored.
  const w = world(
    "log",
    [op("Burn", "log", "warm", "log", 1), op("Build", "log", "hut", "", 5)],
    "warm hut",
  );
  const outcome = run(w, forward());
  assert.deepEqual(steps(outcome), ["Build", "Burn"]);
  // The start and the state after `Build` are expanded. The state after `Burn` is created, and
  // it is found dead before it could be expanded.
  assert.deepEqual(counts(outcome), [2, 4]);
});

test("forward/conditions that share a variable need one object", () => {
  const w = world(
    "tree(oak) log(birch)",
    [
      op("Fell ?t", "tree(?t)", "felled(?t)", "tree(?t)", 1),
      op("Split ?t", "felled(?t)", "log(?t)", "", 1),
    ],
    "log(?x) felled(?x)",
  );
  assert.deepEqual(steps(run(w, forward())), ["Fell oak", "Split oak"]);
});

test("forward/two parameters may name one object", () => {
  const pair = op("Pair ?a ?b", "loose(?a) loose(?b)", "tied", "", 1);
  assert.deepEqual(steps(run(world("loose(rope)", [pair], "tied"), forward())), ["Pair rope rope"]);
});

test("forward/an add wins over a delete of the same step", () => {
  const refresh = op("Refresh ?x", "old(?x)", "old(?x) new(?x)", "old(?x)", 1);
  const outcome = run(world("old(a)", [refresh], "old(a) new(a)"), forward());
  assert.deepEqual(steps(outcome), ["Refresh a"]);
});

test("forward/a cheap route that is too long does not hide the short one", () => {
  const w = world(
    "s",
    [
      op("One", "s", "half", "s", 1),
      op("Two", "half", "mid", "half", 1),
      op("Leap", "s", "mid", "s", 5),
      op("Last", "mid", "done", "", 1),
    ],
    "done",
  );
  assert.deepEqual(steps(run(w, forward())), ["One", "Two", "Last"]);

  const limited = run(w, forward({ maxPlanLength: 2 }));
  assert.deepEqual(steps(limited), ["Leap", "Last"]);
  assert.equal(limited.diagnostics.planLengthBoundPruned, true);

  const none = run(w, forward({ maxPlanLength: 1 }));
  assert.equal(failure(none).failureKind, "searchExhausted");
  assert.equal(none.diagnostics.planLengthBoundPruned, true);
});

test("forward/a sum past the largest cost is the largest cost", () => {
  const w = world(
    "s",
    [op("One", "s", "mid", "s", Number.MAX_VALUE), op("Two", "mid", "done", "", Number.MAX_VALUE)],
    "done",
  );
  for (const o of [forward(), forwardFast()]) {
    const outcome = run(w, o);
    assert.deepEqual(steps(outcome), ["One", "Two"]);
    assert.equal(totalCost(outcome), Number.MAX_VALUE);
  }
});

test("forward/the iteration cap is compared just before an expansion", () => {
  const w = rooms("at(c)");
  // The goal state is popped after two expansions, and is returned at a cap of two.
  const outcome = run(w, forward({ maxIterations: 2 }));
  assert.equal(outcome.diagnostics.nodesExpanded, 2);
  assert.equal(steps(outcome).length, 2);

  const short = run(w, forward({ maxIterations: 1 }));
  assert.equal(failure(short).failureKind, "iterationLimitReached");
  assert.equal(short.diagnostics.nodesExpanded, 1);

  // A queue that empties at the cap is still a search that ended.
  const impossible = run(rooms("at(a) at(c)"), forward({ maxIterations: 3 }));
  assert.equal(failure(impossible).failureKind, "searchExhausted");
});

test("forward/the created-node limit trips on the node past it", () => {
  const w = rooms("at(c)");
  const created = run(w, forward()).diagnostics.nodesCreated;
  assert.equal(run(w, forward({ maxNodesCreated: created })).kind, "success");
  for (let limit = 0; limit < created; limit++) {
    const outcome = run(w, forward({ maxNodesCreated: limit }));
    assert.equal(failure(outcome).failureKind, "nodeLimitReached");
    assert.equal(outcome.diagnostics.nodesCreated, limit);
  }
});

test("forward/the search checks cancellation and the timeout", () => {
  // The clock is read at every check. A run's checks are the same each time, so stopping it at
  // each reading in turn visits every checkpoint.
  const w = rooms("at(a) at(c)");
  const full = tickingClock();
  const whole = run(w, forward({ timeoutMs: 86_400_000, clock: full.now }));
  const readings = full.readings();
  let stoppedAfterAnExpansion = false;
  for (let at = 1; at < readings - 1; at++) {
    const outcome = run(w, forward({ timeoutMs: at, clock: tickingClock().now }));
    assert.equal(failure(outcome).failureKind, "timeoutReached", `at reading ${at} of ${readings}`);
    assert.ok(outcome.diagnostics.nodesExpanded <= whole.diagnostics.nodesExpanded);
    assert.ok(outcome.diagnostics.nodesCreated <= whole.diagnostics.nodesCreated);
    stoppedAfterAnExpansion ||= outcome.diagnostics.nodesExpanded > 0;
  }
  assert.ok(stoppedAfterAnExpansion);

  const controller = new AbortController();
  controller.abort();
  const cancelled = run(w, forward({ signal: controller.signal }));
  assert.equal(failure(cancelled).failureKind, "cancelled");
});

test("forward/a plan step lists its facts as the operator does", () => {
  const chop = op("Chop ?t", "mature(?t) hasAxe", "log(?t) felled(?t)", "mature(?t)", 4);
  const outcome = run(world("mature(oak) hasAxe", [chop], "log(oak)"), forward());
  assert.ok(outcome.kind === "success");
  const step = outcome.plan.steps[0];
  assert.deepEqual(step.preconditions.map(String), ["mature(oak)", "hasAxe"]);
  assert.deepEqual(step.addList.map(String), ["log(oak)", "felled(oak)"]);
  assert.deepEqual(step.deleteList.map(String), ["mature(oak)"]);
});

// --- interchangeable objects ---

const chopOp = (price: Price = 1): OperatorSchema =>
  op("Chop ?t", "axe tree(?t)", "log(?t)", "tree(?t)", price);

const trees = (count: number, chop: OperatorSchema, goal: string): World =>
  world(
    `axe ${many("tree", count)}`,
    [chop, op("Saw ?t", "log(?t)", "plank(?t)", "log(?t)", 1)],
    goal,
  );

test("forward/more trees of the same kind cost no more nodes", () => {
  const few = run(trees(10, chopOp(), "log(?a) plank(?b)"), forward());
  const lots = run(trees(300, chopOp(), "log(?a) plank(?b)"), forward());
  assert.equal(totalCost(few), 3);
  assert.equal(totalCost(lots), 3);
  assert.deepEqual(counts(few), counts(lots));
});

test("forward/an object that the goal names is not interchangeable", () => {
  assert.deepEqual(steps(run(trees(20, chopOp(), "log(t7)"), forward())), ["Chop t7"]);
});

test("forward/an object that a cost function receives is not interchangeable", () => {
  const far = chopOp((args) => {
    const tree = args.get("t");
    assert.ok(tree.kind === "known");
    return { t0: 9, t1: 2 }[String(tree.value)] ?? 5;
  });
  const outcome = run(trees(3, far, "log(?a)"), forward());
  assert.deepEqual(steps(outcome), ["Chop t1"]);
  assert.equal(totalCost(outcome), 2);
});

// --- diagnostics ---

test("forward/the closest state misses the fewest conditions, and the earliest wins a tie", () => {
  const w = world("a", [op("P", "a", "p b", "a", 1), op("Q", "a", "q b", "a", 5)], "q p");
  const outcome = run(w, forward());
  assert.equal(failure(outcome).failureKind, "searchExhausted");
  // After `P` and after `Q` one condition is missing, but both are dead ends, so only the start
  // was expanded, and it misses both. They come in canonical order.
  assert.deepEqual(closest(outcome), ["p", "q"]);
  assert.equal(outcome.diagnostics.closestPartialPlanLength, 0);

  // The start and the state at `c` each miss one condition, and the start came first.
  const tie = run(rooms("at(a) at(c)"), forward());
  assert.deepEqual(closest(tie), ["at(c)"]);
  assert.equal(tie.diagnostics.closestPartialPlanLength, 0);

  const later = run(rooms("at(b) at(c)"), forward());
  assert.deepEqual(closest(later), ["at(c)"]);
  assert.equal(later.diagnostics.closestPartialPlanLength, 1);
});

test("forward/an observer gets no event", () => {
  let events = 0;
  const observer = (): void => {
    events++;
  };
  const w = rooms("at(c)");
  for (const strategy of [PlanningStrategy.forward, PlanningStrategy.forwardFast]) {
    const plain = run(w, options({ strategy }));
    const watched = run(w, options({ strategy, observer }));
    assert.deepEqual(steps(watched), steps(plain));
    assert.deepEqual(counts(watched), counts(plain));
  }
  assert.equal(events, 0);
  // The same observer hears the backward search, so silence above means something.
  run(w, options({ strategy: PlanningStrategy.backward(), observer }));
  assert.ok(events > 0);
});

// --- generated worlds against an exhaustive search ---

/** A small seeded generator (mulberry32), so that a failure names a world to run again. */
class Random {
  #state: number;

  constructor(seed: number) {
    this.#state = seed >>> 0;
  }

  below(limit: number): number {
    this.#state = (this.#state + 0x6d2b79f5) >>> 0;
    let x = this.#state;
    x = Math.imul(x ^ (x >>> 15), x | 1);
    x ^= x + Math.imul(x ^ (x >>> 7), x | 61);
    return ((x ^ (x >>> 14)) >>> 0) % limit;
  }

  percent(chance: number): boolean {
    return this.below(100) < chance;
  }

  pick<T>(from: ReadonlyArray<T>): T {
    return from[this.below(from.length)];
  }
}

const PREDICATES: ReadonlyArray<readonly [string, number]> = [
  ["p", 1],
  ["q", 1],
  ["r", 2],
  ["s", 0],
  ["u", 1],
];

function randomFact(random: Random, terms: ReadonlyArray<string>): string {
  const [name, arity] = random.pick(PREDICATES);
  const args = Array.from({ length: arity }, () => random.pick(terms));
  return args.length === 0 ? name : `${name}(${args.join(",")})`;
}

const randomFacts = (random: Random, count: number, terms: ReadonlyArray<string>): string[] =>
  Array.from({ length: count }, () => randomFact(random, terms));

/**
 * A small world of whole costs. `m0`, `m1` and `m2` hold the same facts in most worlds, and
 * nothing names them there, so they are interchangeable.
 */
function randomWorld(seed: number): World {
  const random = new Random(seed);
  const alike = random.percent(70);
  const named = alike ? ["a"] : ["a", "m0", "m1"];
  const start: string[] = [];
  for (let i = random.below(3); i >= 0; i--) {
    const made = randomFact(random, ["a", "m"]);
    for (const member of ["m0", "m1", "m2"]) start.push(made.replaceAll("m", member));
  }
  if (!alike) start.push(...randomFacts(random, 1, named));

  const operators: OperatorSchema[] = [];
  const operatorCount = 1 + random.below(4);
  for (let number = 0; number < operatorCount; number++) {
    const needs = randomFacts(random, 1 + random.below(2), ["?x", "?y", "?x", "?y", named[0]]);
    const bound = ["?x", "?y"].filter((variable) => needs.some((need) => need.includes(variable)));
    const terms = [...bound, ...(random.percent(20) ? named : named.slice(0, 1))];
    const adds = randomFacts(random, 1 + random.below(2), terms);
    const deletes = needs.filter(() => random.percent(45));
    if (random.percent(20)) deletes.push(...randomFacts(random, 1, terms));
    // Now and then a variable of the preconditions is not a parameter.
    const parameters = bound.filter(() => random.percent(85));
    const fixed = random.pick([0, 1, 1, 2, 3]);
    const byArguments = (args: StepArguments): number => {
      let sum = 0;
      for (let i = 0; i < args.length; i++) {
        const argument = args.at(i);
        assert.ok(argument.kind === "known");
        for (const unit of String(argument.value)) sum += unit.charCodeAt(0);
      }
      return sum % 4;
    };
    operators.push(
      op(
        `Op${number} ${parameters.join(" ")}`,
        needs.join(" "),
        adds.join(" "),
        deletes.join(" "),
        random.percent(15) ? byArguments : fixed,
      ),
    );
  }
  const goal = randomFacts(random, 1 + random.below(3), ["?x", "?z", "?x", named[0]]);
  // A state holds a fact once, however often the generator drew it.
  return world([...new Set(start)].join(" "), operators, goal.join(" "));
}

const keyOfState = (s: State): string => [...s.facts()].map(String).sort().join(" ");

/** Every state one step from `from`, with the price of the step. */
function allMoves(w: World, from: State): Array<[State, number]> {
  const moves: Array<[State, number]> = [];
  for (const schema of w.schemas.schemas) {
    let bindings: Substitution[] = [Substitution.EMPTY];
    for (const need of schema.preconditions) {
      bindings = bindings.flatMap((binding) =>
        [...from.matches(need, binding)].map((found) => found.bindings),
      );
    }
    for (const binding of bindings) {
      const apply = (list: ReadonlyArray<Fact>): GroundFact[] =>
        list.map((f) => ground(binding.applyFact(f)));
      const to = from.apply(apply(schema.deleteList), apply(plainAdds(schema)));
      moves.push([to, priceOf(schema, binding, w.start)]);
    }
  }
  return moves;
}

function priceOf(schema: OperatorSchema, binding: Substitution, start: State): number {
  if (schema.cost.kind === "static") return schema.cost.cost.value;
  const args = StepArguments.of(
    schema.parameters.map((p) => {
      const found = binding.walk(p);
      return [p, isVariable(found) ? undefined : found];
    }),
  );
  return schema.cost.evaluate(args, start).value;
}

/**
 * The least cost of reaching the goal within `maxLength` steps, `"unreachable"` when it cannot be
 * reached, or `"tooLarge"` when the world has more states than this lists: every step that matches
 * is applied to every state, layer by layer.
 */
function exhaustive(w: World, maxLength: number | undefined): number | "unreachable" | "tooLarge" {
  const startKey = keyOfState(w.start);
  let costs = new Map<string, [State, number]>([[startKey, [w.start, 0]]]);
  const moves = new Map<string, Array<[State, number]>>();
  for (let length = 0; length !== maxLength; length++) {
    const next = new Map(costs);
    let changed = false;
    for (const [key, [from, reached]] of costs) {
      let known = moves.get(key);
      if (known === undefined) {
        known = allMoves(w, from);
        moves.set(key, known);
      }
      for (const [to, price] of known) {
        const toKey = keyOfState(to);
        const total = reached + price;
        const best = next.get(toKey);
        if (best === undefined || total < best[1]) {
          next.set(toKey, [to, total]);
          changed = true;
        }
      }
    }
    if (next.size > 400) return "tooLarge";
    costs = next;
    if (!changed) break;
  }
  let least: number | "unreachable" = "unreachable";
  for (const [found, total] of costs.values()) {
    if (w.goal.isSatisfiedBy(found) === undefined) continue;
    if (least === "unreachable" || total < least) least = total;
  }
  return least;
}

/** As `plan` does with a forward strategy, with interchangeable objects not looked for. */
function planWithoutAlike(w: World, o: PlannerOptions, estimate: Estimate): PlanningOutcome {
  const tuning = { detectAlike: false, cutOff: 1_000 };
  return planForward(w.start, w.schemas, w.goal, o, estimate, o.clock(), tuning);
}

test("forward/generated worlds agree with an exhaustive search", () => {
  let solved = 0;
  let impossible = 0;
  let limited = 0;
  let skipping = 0;
  for (let seed = 0; seed < 6_000; seed++) {
    const w = randomWorld(seed);
    if (w.goal.isSatisfiedBy(w.start) !== undefined) continue;
    const maxPlanLength = [undefined, 1, 2, 4][seed % 4];
    const least = exhaustive(w, maxPlanLength);
    if (least === "tooLarge") continue;
    for (const [make, estimate] of [
      [forward, "max"],
      [forwardFast, "sum"],
    ] as const) {
      const o = make(maxPlanLength === undefined ? {} : { maxPlanLength });
      const outcome = run(w, o);
      const untouched = planWithoutAlike(w, o, estimate);
      if (String(counts(outcome)) !== String(counts(untouched))) skipping++;
      for (const found of [outcome, untouched]) {
        const label = `world ${seed}, ${estimate}`;
        if (found.kind === "success" && least !== "unreachable") {
          assert.equal(found.plan.validate(w.start).kind, "valid", label);
          assert.ok(maxPlanLength === undefined || found.plan.steps.length <= maxPlanLength, label);
          const sum = found.plan.steps.reduce((total, step) => total + step.cost.value, 0);
          assert.equal(found.plan.totalCost.value, sum, label);
          if (estimate === "max") assert.equal(found.plan.totalCost.value, least, label);
          solved++;
          if (maxPlanLength !== undefined) limited++;
        } else {
          assert.ok(
            found.kind === "failure" && least === "unreachable",
            `${label}: the least cost is ${least}, and the planner says ${found.kind}`,
          );
          assert.equal(found.failureKind, "searchExhausted", label);
          impossible++;
        }
      }
    }
  }
  // The generator still makes worlds that try each rule.
  assert.ok(solved > 1_000, `${solved} solved`);
  assert.ok(impossible > 1_000, `${impossible} impossible`);
  assert.ok(limited > 500, `${limited} with a length limit`);
  assert.ok(skipping > 100, `${skipping} where a step was skipped`);
});

// --- true limits (ADR-0017) ---

/**
 * `schema` with a static cost in place of a computed one: the generator's cost function needs
 * every argument known, which only forward search gives it.
 */
const fixedCost = (schema: OperatorSchema): OperatorSchema =>
  schema.cost.kind === "static"
    ? schema
    : unwrap(
        OperatorSchema.create({
          name: schema.name,
          parameters: schema.parameters,
          preconditions: schema.preconditions,
          addList: schema.addList,
          deleteList: schema.deleteList,
          cost: ActionCost.static(unwrap(Cost.create(2))),
        }),
      );

/** Every state the operators can reach from the start, or `undefined` when there are over 400. */
function reachableStates(w: World): State[] | undefined {
  const known = new Map<string, State>([[keyOfState(w.start), w.start]]);
  // A map is walked in insertion order, entries added during the walk included.
  for (const from of known.values()) {
    for (const [to] of allMoves(w, from)) {
      known.set(keyOfState(to), to);
      if (known.size > 400) return undefined;
    }
  }
  return [...known.values()];
}

/**
 * Random limits, each with the least count that is true in every one of `states`. The patterns
 * share only the key, as registration requires.
 */
function trueLimits(random: Random, states: ReadonlyArray<State>): Limit[] {
  const limits: Limit[] = [];
  for (let n = 0; n < 4; n++) {
    const keyed = random.percent(50);
    let fresh = 0;
    const patterns: Fact[] = [];
    for (let i = random.below(2); i >= 0; i--) {
      const [name, arity] = random.pick(PREDICATES);
      if (keyed && arity === 0) continue;
      const keyAt = random.below(Math.max(arity, 1));
      const args = Array.from({ length: arity }, (_, at) => {
        if (keyed && at === keyAt) return v("k");
        return random.percent(30) ? c(random.pick(["a", "m0", "m1"])) : v(`f${fresh++}`);
      });
      patterns.push(fact(name, ...args));
    }
    if (patterns.length === 0) continue;
    let count = 1;
    for (const found of states) {
      // For each value of the key, the facts that match a pattern.
      const groups = new Map<string, Set<string>>();
      for (const pattern of patterns) {
        for (const match of found.matches(pattern, Substitution.EMPTY)) {
          const key = keyed ? String(match.bindings.walk(v("k"))) : "";
          let group = groups.get(key);
          if (group === undefined) {
            group = new Set();
            groups.set(key, group);
          }
          group.add(String(match.fact));
        }
      }
      for (const group of groups.values()) count = Math.max(count, group.size);
    }
    limits.push(Limit.of(count, keyed ? [v("k")] : [], patterns));
  }
  return limits;
}

// A true limit only removes search: `forward` gives the same least cost or the same "impossible"
// with and without it, and `backward` never calls a goal impossible that has a plan.
test("forward/true limits change no answer", () => {
  let solvable = 0;
  let impossible = 0;
  let provedByLimits = 0;
  const backward = options({
    strategy: PlanningStrategy.backward(),
    maxIterations: 100,
    // Without a length limit some searches reject candidates without end and create no node.
    maxPlanLength: 5,
  });
  const exhausted = (outcome: PlanningOutcome): boolean =>
    outcome.kind === "failure" && outcome.failureKind === "searchExhausted";
  const answer = (outcome: PlanningOutcome): number | string =>
    outcome.kind === "success" ? outcome.plan.totalCost.value : outcome.failureKind;
  for (let seed = 0; seed < 1_500; seed++) {
    const made = randomWorld(seed);
    const plain = {
      ...made,
      schemas: unwrap(SchemaSet.create(made.schemas.schemas.map(fixedCost))),
    };
    if (plain.goal.isSatisfiedBy(plain.start) !== undefined) continue;
    const states = reachableStates(plain);
    if (states === undefined) continue;
    const limits = trueLimits(new Random(seed ^ 0x5eed), states);
    const limited = {
      ...plain,
      schemas: unwrap(SchemaSet.create(plain.schemas.schemas, limits)),
    };
    const label = `world ${seed}, ${limits.join("; ")}`;
    const hasPlan = states.some((found) => plain.goal.isSatisfiedBy(found) !== undefined);

    const without = answer(run(plain, forward()));
    assert.equal(answer(run(limited, forward())), without, label);
    assert.equal(typeof without === "number", hasPlan, label);

    const within = exhaustive(plain, 5);
    if (within === "tooLarge") continue;
    const withLimits = run(limited, backward);
    if (within !== "unreachable") {
      solvable++;
      assert.ok(!exhausted(withLimits), label);
    } else {
      impossible++;
      if (exhausted(withLimits) && !exhausted(run(plain, backward))) provedByLimits++;
    }
    if (withLimits.kind === "success") {
      assert.equal(withLimits.plan.validate(plain.start).kind, "valid", label);
    } else {
      assert.notEqual(withLimits.failureKind, "limitBroken", `${label}: ${withLimits}`);
    }
  }
  // Otherwise the limits did nothing and the test shows nothing.
  const seen = `${solvable} solvable, ${impossible} impossible, ${provedByLimits} proved by limits`;
  assert.ok(solvable > 100 && impossible > 500 && provedByLimits > 20, seen);
});

test("forward/the order of the start facts changes nothing", () => {
  const seen = (outcome: PlanningOutcome): unknown => [
    outcome.kind === "success" ? outcome.plan.steps.map(String) : outcome.failureKind,
    counts(outcome),
    outcome.diagnostics.groundSteps,
    closest(outcome),
    outcome.diagnostics.closestPartialPlanLength,
  ];
  for (let seed = 0; seed < 1_500; seed++) {
    const w = randomWorld(seed);
    const reversed = { ...w, start: State.fromFacts([...w.start.facts()].reverse()) };
    for (const o of [forward(), forwardFast()]) {
      assert.deepEqual(seen(run(reversed, o)), seen(run(w, o)), `world ${seed}`);
    }
  }
});
