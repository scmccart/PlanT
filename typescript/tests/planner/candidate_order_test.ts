// The order in which the resolve move tries the facts that match a condition (change
// `deterministic-candidate-order`; openspec `regressive-planning`: "Resolve candidates are tried in
// a specified order", "A state's default ordering is the host's ordering when the call supplies
// none", and "A planning result does not depend on how the state was built").
//
// The world is the spec's: `Use(?x)` needs `has(?x)` and adds `done`, and the goal is `[done]`.
// Every `has` fact resolves the one precondition at the same `f`, so the candidate pushed first is
// the one the plan uses.
//
// A TypeScript state enumerates a bucket in the order its facts were added, so a state built once
// shows one order only. Each test here therefore plans from states built in more than one
// insertion order: an order the planner leaves to the store shows up as two different answers.

import { test } from "node:test";
import assert from "node:assert/strict";
import fc from "fast-check";
import { type CandidateOrdering, State } from "../../src/fact_store/mod.ts";
import {
  ActionCost,
  Cost,
  Goal,
  OperatorSchema,
  PlannerOptions,
  type PlanningOutcome,
  type SearchEvent,
  SchemaSet,
} from "../../src/planner/mod.ts";
import { compareCanonical, Constant, type Fact, GroundFact } from "../../src/unification/mod.ts";
import {
  c,
  fact,
  unwrap,
  v,
  planBackward as plan,
  backwardInit,
  type BackwardInit,
} from "../helpers.ts";

const has = (name: string): GroundFact => unwrap(GroundFact.create("has", [c(name)]));
const hasA = has("a");
const hasB = has("b");

const useSchemas = (): SchemaSet =>
  unwrap(
    SchemaSet.create([
      unwrap(
        OperatorSchema.create({
          name: "Use",
          parameters: [v("x")],
          preconditions: [fact("has", v("x"))],
          addList: [fact("done")],
          cost: ActionCost.static(unwrap(Cost.create(1))),
        }),
      ),
    ]),
  );
const useGoal = (): Goal => Goal.of([fact("done")]);

const rankAllFactsEqual: CandidateOrdering = () => 0;
// `has(b)` sorts before every other fact; canonical order alone would try `has(a)` first.
const preferHasB: CandidateOrdering = (x: GroundFact, y: GroundFact) =>
  Number(!x.equals(hasB)) - Number(!y.equals(hasB));

function planUse(state: State, init: BackwardInit = {}): PlanningOutcome {
  return plan(state, useSchemas(), useGoal(), unwrap(PlannerOptions.create(backwardInit(init))));
}

/** What one planning call returned, without the elapsed time. */
interface Outcome {
  readonly steps: ReadonlyArray<string>;
  readonly totalCost: number;
  readonly nodesExpanded: number;
}

function outcomeOf(outcome: PlanningOutcome): Outcome {
  if (outcome.kind !== "success") {
    throw new Error(`expected a plan, got the failure ${outcome.failureKind}`);
  }
  return {
    steps: outcome.plan.steps.map(String),
    totalCost: outcome.plan.totalCost.value,
    nodesExpanded: outcome.diagnostics.nodesExpanded,
  };
}

/** The facts the resolve move tried, in the order it pushed them. */
function resolveOrder(state: State, init: BackwardInit = {}): string[] {
  const events: SearchEvent[] = [];
  planUse(state, { ...init, observer: (event: SearchEvent) => events.push(event) });
  return events.flatMap((event) =>
    event.kind === "nodeCreated" && event.move?.kind === "resolved"
      ? [String(event.move.fact)]
      : [],
  );
}

// Two ways to write the same two facts. The first is the spec's, and the one that fails when the
// planner follows insertion order; the second is there so that a planner following *reverse*
// insertion order fails too.
const INSERTION_ORDERS: ReadonlyArray<readonly [string, ReadonlyArray<GroundFact>]> = [
  ["has(b) then has(a)", [hasB, hasA]],
  ["has(a) then has(b)", [hasA, hasB]],
];

/**
 * Plans the `Use` world from a state built in each insertion order and expects the one step
 * `expectedStep` from both. `defaultOrdering` is the state's default; `init` holds the call's
 * options.
 */
function assertEveryBuildPlans(
  expectedStep: string,
  init: BackwardInit = {},
  defaultOrdering?: CandidateOrdering,
): void {
  const planned = INSERTION_ORDERS.map(([label, facts]) => {
    const steps = outcomeOf(planUse(State.fromFacts(facts, defaultOrdering), init)).steps;
    return `${label}: [${steps.join(", ")}]`;
  });
  assert.deepEqual(
    planned,
    INSERTION_ORDERS.map(([label]) => `${label}: [${expectedStep}]`),
  );
}

// --- an ordering for the call, or none ---

test("candidate-order/with no candidate ordering, resolve tries matches in canonical order", () => {
  // The spec's "No host ordering" scenario, as written: the state holds `has(b)` and `has(a)`.
  const state = State.fromFacts([hasB, hasA]);

  assert.deepEqual(outcomeOf(planUse(state)).steps, ["Use(a)"]);
  assert.deepEqual(resolveOrder(state), ["has(a)", "has(b)"]);
  assertEveryBuildPlans("Use(a)");
});

test("candidate-order/an ordering for the call that ranks all facts equal falls back to canonical order", () => {
  assertEveryBuildPlans("Use(a)", { candidateOrdering: rankAllFactsEqual });
});

test("candidate-order/the host's ordering is asked about each pair once, not again by the store", () => {
  // Two matches need one comparison. A store that sorted the bucket first would add another.
  let calls = 0;
  const counting: CandidateOrdering = () => {
    calls += 1;
    return 0;
  };

  planUse(State.fromFacts([hasB, hasA]), { candidateOrdering: counting });
  assert.equal(calls, 1, "an ordering for the call");

  calls = 0;
  planUse(State.fromFacts([hasB, hasA], counting));
  assert.equal(calls, 1, "the state's default ordering");
});

test("candidate-order/an ordering for the call that prefers a fact still decides first", () => {
  assertEveryBuildPlans("Use(b)", { candidateOrdering: preferHasB });
});

test("candidate-order/an ordering that decides some pairs leaves only its ties to canonical order", () => {
  // `has(c)` first; `has(a)` and `has(b)` tie, and the canonical order must place them. Neither
  // insertion order below is the expected order, so neither passes by following the store.
  const hasC = has("c");
  const preferHasC: CandidateOrdering = (x: GroundFact, y: GroundFact) =>
    Number(!x.equals(hasC)) - Number(!y.equals(hasC));

  for (const facts of [
    [hasC, hasB, hasA],
    [hasB, hasA, hasC],
  ]) {
    const inserted = facts.map(String).join(", ");
    assert.deepEqual(
      resolveOrder(State.fromFacts(facts), { candidateOrdering: preferHasC }),
      ["has(c)", "has(a)", "has(b)"],
      `ordering for the call, state built ${inserted}`,
    );
    assert.deepEqual(
      resolveOrder(State.fromFacts(facts, preferHasC)),
      ["has(c)", "has(a)", "has(b)"],
      `state default ordering, state built ${inserted}`,
    );
  }
});

// --- how the state was built ---

test("candidate-order/a state built twenty times plans identically each time", () => {
  // The spec's "The same state built twice" scenario. Insertion order is all a TypeScript state
  // keeps of how it was built, so twenty builds from one fact list cannot differ here; the test
  // that can fail in this port is the next one. This one keeps the scenario covered should the
  // store ever stop enumerating in insertion order.
  const outcomes = Array.from({ length: 20 }, () =>
    outcomeOf(planUse(State.fromFacts([hasB, hasA]))),
  );

  assert.equal(outcomes.length, 20);
  for (const outcome of outcomes) assert.deepEqual(outcome, outcomes[0]);
});

test("candidate-order/states holding the same facts plan the same however they were built", () => {
  // Asserts agreement only, not which plan: it must fail whenever the order is left to the store,
  // whatever order a fix chooses. The bucket's insertion order is given after each build.
  const builds: ReadonlyArray<readonly [string, State]> = [
    ["fromFacts has(a), has(b)", State.fromFacts([hasA, hasB])], // a, b
    ["fromFacts has(b), has(a)", State.fromFacts([hasB, hasA])], // b, a
    ["empty, add has(b), add has(a)", State.empty().add(hasB).add(hasA)], // b, a
    ["remove has(a) and add it back", State.fromFacts([hasA, hasB]).remove(hasA).add(hasA)], // b, a
    ["apply with has(a) deleted and added", State.fromFacts([hasA, hasB]).apply([hasA], [hasA])], // b, a
  ];
  for (const [, state] of builds) assert.ok(state.equals(builds[0][1]));

  const outcomes = builds.map(([label, state]) => ({ label, ...outcomeOf(planUse(state)) }));

  const first = outcomeOf(planUse(builds[0][1]));
  assert.deepEqual(
    outcomes,
    builds.map(([label]) => ({ label, ...first })),
  );
});

// --- the failure rail: a result decided by the iteration cap ---

// The spec's node-count world. `p0(?x)` matches `p0(b)` and `p0(c)`, and which is tried first
// changes how many nodes the search expands: six with `p0(b)` first, which is the canonical order,
// and five with `p0(c)` first. The corpus twins of this world (`fact-order-nodes`,
// `fact-order-iteration-cap`, and their `-swapped` files) pin the steps and the failure kind; they
// carry no node count, so the counts and the failure's diagnostics are pinned here.
const nodeCountSchemas = (): SchemaSet => {
  const schema = (
    name: string,
    preconditions: ReadonlyArray<Fact>,
    addList: ReadonlyArray<Fact>,
  ): OperatorSchema =>
    unwrap(OperatorSchema.create({ name, parameters: [v("x")], preconditions, addList }));
  return unwrap(
    SchemaSet.create([
      schema("S0", [], [fact("p2", v("x"))]),
      schema("S1", [fact("p2", v("x")), fact("p0", v("x"))], [fact("p3", v("x"))]),
      schema("S2", [fact("p2", v("x"))], [fact("p4", v("x"))]),
    ]),
  );
};
const nodeCountGoal = (): Goal => Goal.of([fact("p4", c("c")), fact("p3", v("x"))]);

const ground = (functor: string, name: string): GroundFact =>
  unwrap(GroundFact.create(functor, [c(name)]));
const p0C = ground("p0", "c");

// The two fact lists of the corpus twins: the `p0` facts in either order, then `p2(a)`.
const NODE_COUNT_FACT_ORDERS: ReadonlyArray<readonly [string, ReadonlyArray<GroundFact>]> = [
  ["p0(b), p0(c), p2(a)", [ground("p0", "b"), p0C, ground("p2", "a")]],
  ["p0(c), p0(b), p2(a)", [p0C, ground("p0", "b"), ground("p2", "a")]],
];

function planNodeCount(facts: ReadonlyArray<GroundFact>, init: BackwardInit = {}): PlanningOutcome {
  return plan(
    State.fromFacts(facts),
    nodeCountSchemas(),
    nodeCountGoal(),
    unwrap(PlannerOptions.create(backwardInit(init))),
  );
}

test("candidate-order/the node-count world plans in six nodes from either fact order", async (t) => {
  for (const [label, facts] of NODE_COUNT_FACT_ORDERS) {
    await t.test(`state built ${label}`, () => {
      assert.deepEqual(outcomeOf(planNodeCount(facts)), {
        steps: ["S0(c)", "S2(c)", "S1(c)"],
        totalCost: 3,
        nodesExpanded: 6,
      });
    });
  }
});

test("candidate-order/an iteration cap of five trips in the node-count world from either fact order", async (t) => {
  // The cap sits between the two counts, so an order left to the store returns a plan from the
  // state whose `p0(c)` was added first.
  for (const [label, facts] of NODE_COUNT_FACT_ORDERS) {
    await t.test(`state built ${label}`, () => {
      const outcome = planNodeCount(facts, { maxIterations: 5 });

      if (outcome.kind !== "failure") {
        const steps = outcome.plan.steps.map(String).join(", ");
        assert.fail(`expected the iteration cap to trip, got the plan [${steps}]`);
      }
      assert.equal(outcome.failureKind, "iterationLimitReached");

      // The capped search is the first five expansions of the uncapped one, whose sixth accepts
      // the solution. So the closest node has nothing left open and all three steps.
      const diagnostics = outcome.diagnostics;
      assert.equal(diagnostics.nodesExpanded, 5);
      assert.deepEqual(diagnostics.closestGoalSet.map(String), []);
      assert.equal(diagnostics.closestPartialPlanLength, 3);
      assert.equal(diagnostics.planLengthBoundPruned, false);
    });
  }
});

test("candidate-order/an ordering that tries p0(c) first plans the node-count world under the cap of five", async (t) => {
  // Why the corpus twins say they are expected to change under another ordering: the same world
  // and the same cap return the plan once a host ordering puts `p0(c)` ahead of `p0(b)`.
  const preferP0C: CandidateOrdering = (x: GroundFact, y: GroundFact) =>
    Number(!x.equals(p0C)) - Number(!y.equals(p0C));

  for (const [label, facts] of NODE_COUNT_FACT_ORDERS) {
    await t.test(`state built ${label}`, () => {
      const outcome = planNodeCount(facts, { maxIterations: 5, candidateOrdering: preferP0C });

      assert.deepEqual(outcomeOf(outcome), {
        steps: ["S0(c)", "S2(c)", "S1(c)"],
        totalCost: 3,
        nodesExpanded: 5,
      });
    });
  }
});

// --- the failure rail: the diagnostics of a failure ---

// The spec's "A failure's diagnostics" scenario, which the cap world above does not exercise: its
// closest goal set is empty from either fact order. Here the goal's `p0(?x)` matches `p0(b)` and
// `p0(c)`, and each binding leaves a different condition open: `r(b)`, which only `Sb` adds and
// which needs `ub`, or `r(c)`, which only `Sc` adds and which needs `wc`. A cap of two stops the
// search after the root and the first of the two resolve children, so the closest goal set names
// the fact that was tried first.
const diagnosticsSchemas = (): SchemaSet => {
  const schema = (name: string, precondition: string, added: string): OperatorSchema =>
    unwrap(
      OperatorSchema.create({
        name,
        preconditions: [fact(precondition)],
        addList: [fact("r", c(added))],
        cost: ActionCost.static(unwrap(Cost.create(1))),
      }),
    );
  return unwrap(SchemaSet.create([schema("Sb", "ub", "b"), schema("Sc", "wc", "c")]));
};
const diagnosticsGoal = (): Goal => Goal.of([fact("p0", v("x")), fact("r", v("x"))]);

const flag = (functor: string): GroundFact => unwrap(GroundFact.create(functor, []));

// The same four facts, with the two `p0` facts in either order.
const DIAGNOSTICS_FACT_ORDERS: ReadonlyArray<readonly [string, ReadonlyArray<GroundFact>]> = [
  ["p0(b), p0(c), ub, wc", [ground("p0", "b"), p0C, flag("ub"), flag("wc")]],
  ["p0(c), p0(b), ub, wc", [p0C, ground("p0", "b"), flag("ub"), flag("wc")]],
];

/** What a failed planning call reported, without the elapsed time. */
interface FailureReport {
  readonly failureKind: string;
  readonly nodesExpanded: number;
  readonly closestGoalSet: ReadonlyArray<string>;
  readonly closestPartialPlanLength: number;
}

function planDiagnostics(facts: ReadonlyArray<GroundFact>, init: BackwardInit = {}): FailureReport {
  const outcome = plan(
    State.fromFacts(facts),
    diagnosticsSchemas(),
    diagnosticsGoal(),
    unwrap(PlannerOptions.create(backwardInit({ maxIterations: 2, ...init }))),
  );
  if (outcome.kind !== "failure") {
    const steps = outcome.plan.steps.map(String).join(", ");
    throw new Error(`expected the iteration cap to trip, got the plan [${steps}]`);
  }
  return {
    failureKind: outcome.failureKind,
    nodesExpanded: outcome.diagnostics.nodesExpanded,
    closestGoalSet: outcome.diagnostics.closestGoalSet.map(String),
    closestPartialPlanLength: outcome.diagnostics.closestPartialPlanLength,
  };
}

test("candidate-order/a tripped cap reports the same closest goal set from either fact order", async (t) => {
  // `p0(b)` is tried first, whichever way the state was built. Expanding its child regresses
  // `r(b)` through `Sb`, which leaves `ub` open after one step; then the cap trips.
  for (const [label, facts] of DIAGNOSTICS_FACT_ORDERS) {
    await t.test(`state built ${label}`, () => {
      assert.deepEqual(planDiagnostics(facts), {
        failureKind: "iterationLimitReached",
        nodesExpanded: 2,
        closestGoalSet: ["ub"],
        closestPartialPlanLength: 1,
      });
    });
  }
});

test("candidate-order/an ordering that tries p0(c) first changes the closest goal set of the tripped cap", async (t) => {
  // The other half of the claim: the closest goal set does follow the order the two facts are
  // tried in, so the test above cannot pass for a reason other than that order.
  const preferP0C: CandidateOrdering = (x: GroundFact, y: GroundFact) =>
    Number(!x.equals(p0C)) - Number(!y.equals(p0C));

  for (const [label, facts] of DIAGNOSTICS_FACT_ORDERS) {
    await t.test(`state built ${label}`, () => {
      assert.deepEqual(planDiagnostics(facts, { candidateOrdering: preferP0C }), {
        failureKind: "iterationLimitReached",
        nodesExpanded: 2,
        closestGoalSet: ["wc"],
        closestPartialPlanLength: 1,
      });
    });
  }
});

// --- a state's default ordering (design D7) ---

test("candidate-order/a state default ordering that ranks all facts equal falls back to canonical order", () => {
  // No ordering for the call, so the state's default is the host's ordering. It ranks the two
  // facts equal, and the canonical order must break that tie.
  assertEveryBuildPlans("Use(a)", {}, rankAllFactsEqual);
});

test("candidate-order/a state default ordering that prefers a fact decides first", () => {
  // No ordering for the call. Sorting by the canonical order alone here would override the
  // state's default and plan `Use(a)`.
  assertEveryBuildPlans("Use(b)", {}, preferHasB);
});

test("candidate-order/an ordering for the call replaces the state default ordering", () => {
  // The call's ordering ranks the two facts equal, so the canonical order decides. The state's
  // default, which prefers `has(b)`, is not consulted as a second key.
  assertEveryBuildPlans("Use(a)", { candidateOrdering: rankAllFactsEqual }, preferHasB);
});

// --- the rule as a property ---

// A `has/1` fact and the rank a host ordering gives it. Few ranks, so ties are common.
interface RankedFact {
  readonly fact: GroundFact;
  readonly rank: number;
}

// Letters and integers render differently, so a fact's text identifies it. "B" sorts before "a" by
// code point and after it by locale, and an integer and a string compare by kind: an order that is
// not the canonical one gets these wrong.
const rankedFact: fc.Arbitrary<RankedFact> = fc.record({
  fact: fc
    .oneof(
      fc.constantFrom("a", "b", "c", "d", "B", "aa").map((name: string) => c(name)),
      fc.integer({ min: -2, max: 11 }).map((n: number) => Constant.long(BigInt(n))),
    )
    .map((constant) => unwrap(GroundFact.create("has", [constant]))),
  rank: fc.integer({ min: 0, max: 2 }),
});

// The array's own order is the insertion order.
const rankedFacts: fc.Arbitrary<RankedFact[]> = fc.uniqueArray(rankedFact, {
  minLength: 2,
  maxLength: 8,
  selector: (ranked: RankedFact) => String(ranked.fact),
});

const orderingSource = fc.constantFrom("none", "call", "stateDefault");

test("candidate-order/resolve order is the host's ordering, then canonical order, for any insertion order", () => {
  fc.assert(
    fc.property(rankedFacts, orderingSource, (ranked, source) => {
      const ranks = new Map(ranked.map(({ fact: f, rank }) => [String(f), rank]));
      const rankOf = (f: Fact | GroundFact): number => ranks.get(String(f)) ?? 0;
      const byRank: CandidateOrdering = (x: GroundFact, y: GroundFact) => rankOf(x) - rankOf(y);
      const facts = ranked.map(({ fact: f }) => f);

      const state = State.fromFacts(facts, source === "stateDefault" ? byRank : undefined);
      const init: BackwardInit = source === "call" ? { candidateOrdering: byRank } : {};
      const expected = [...facts]
        .sort((x, y) => (source === "none" ? 0 : byRank(x, y)) || compareCanonical(x, y))
        .map(String);

      assert.deepEqual(
        resolveOrder(state, init),
        expected,
        `ordering from ${source}; inserted ${facts.join(", ")}; ranks ${[...ranks.values()]}`,
      );
      assert.deepEqual(outcomeOf(planUse(state, init)).steps, [
        `Use(${expected[0].slice("has(".length, -1)})`,
      ]);
    }),
    { numRuns: 300 },
  );
});
