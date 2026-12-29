// The search observer (openspec `search-observation`). The shared fixtures pin exact traces; these
// tests cover the guarantees around them, and compare observed and unobserved runs of the corpus.

import { test } from "node:test";
import assert from "node:assert/strict";
import { resolve } from "node:path";
import { State } from "../../src/fact_store/mod.ts";
import { load } from "../../src/language/mod.ts";
import {
  Goal,
  type PlanningOutcome,
  PlannerOptions,
  type SearchEvent,
  SchemaSet,
} from "../../src/planner/mod.ts";
import { compareCanonical } from "../../src/unification/mod.ts";
import { collectScenarioFiles } from "../corpus/check.ts";
import { loadScenarioFile } from "../corpus/validate.ts";
import { unwrap, planBackward as plan, backwardInit, type BackwardInit } from "../helpers.ts";

const WOODCUTTER = `
  mature(oak3). mature(birch7). axeAvailable.
  operator GetAxe cost 2 needs axeAvailable adds hasAxe.
  operator Chop(?t) cost 4 needs mature(?t), hasAxe adds log(?t), felled(?t) drops mature(?t).
  operator Split(?l) cost 1 needs log(?l) adds hasFirewood.
`;

function run(text: string, init: BackwardInit = {}): PlanningOutcome {
  const document = unwrap(load(text));
  const options = unwrap(
    PlannerOptions.create(backwardInit({ candidateOrdering: compareCanonical, ...init })),
  );
  return plan(document.state, document.schemas, document.goals[0].goal, options);
}

function observe(text: string, init: BackwardInit = {}): [SearchEvent[], PlanningOutcome] {
  const events: SearchEvent[] = [];
  const outcome = run(text, { ...init, observer: (event: SearchEvent) => events.push(event) });
  return [events, outcome];
}

/** Everything about an outcome except elapsed time. */
function summary(outcome: PlanningOutcome): unknown {
  const d = outcome.diagnostics;
  return {
    result:
      outcome.kind === "success"
        ? [outcome.plan.steps.map(String), outcome.plan.totalCost.value]
        : [outcome.failureKind, String(outcome.ungrounded)],
    nodesExpanded: d.nodesExpanded,
    // Fresh variable numbers are process-wide, so they differ between any two calls.
    closest: d.closestGoalSet.map((fact) => String(fact).replace(/#\d+/g, "")),
    closestPlanLength: d.closestPartialPlanLength,
    pruned: d.planLengthBoundPruned,
  };
}

const dirname: string | undefined = import.meta.dirname;
if (dirname === undefined) throw new Error("import.meta.dirname is unavailable");

test("observer/every corpus scenario has the same outcome observed and unobserved", () => {
  let compared = 0;
  for (const file of collectScenarioFiles(resolve(dirname, "../../../corpus"))) {
    const loaded = loadScenarioFile(file.path);
    assert.ok(loaded.ok, file.relative);
    const scenario = loaded.value;
    const schemas = SchemaSet.create(scenario.schemas, scenario.limits);
    if (!schemas.ok) continue; // a schemaRejection scenario never plans
    // A scenario stopped by the created-node limit delivers up to 200,000 node-creation events.
    // Recording them all here costs seconds and tells nothing more than `node_limit_test.ts`,
    // which observes searches that the limit stops.
    const expected = scenario.expectation;
    if (expected.kind === "failure" && expected.failureKind === "nodeLimitReached") continue;
    // Only the `backward` search reports to an observer.
    if (scenario.options.strategy !== "backward") continue;
    const initial = State.fromFacts(scenario.initialFacts);
    const goal = Goal.of(scenario.goal);
    const init = { ...scenario.options, candidateOrdering: compareCanonical };

    const plain = plan(
      initial,
      schemas.value,
      goal,
      unwrap(PlannerOptions.create(backwardInit(init))),
    );
    const events: SearchEvent[] = [];
    const observed = plan(
      initial,
      schemas.value,
      goal,
      unwrap(
        PlannerOptions.create(
          backwardInit({ ...init, observer: (event: SearchEvent) => events.push(event) }),
        ),
      ),
    );

    assert.deepEqual(summary(observed), summary(plain), file.relative);
    const expanded = events.filter((event) => event.kind === "nodeExpanded").length;
    assert.equal(expanded, observed.diagnostics.nodesExpanded, file.relative);
    const known = new Set<number>();
    // Each pass starts with a root: the first node, and the node after each announcement.
    let rootNext = true;
    for (const event of events) {
      if (event.kind === "passStarted") {
        rootNext = true;
        continue;
      }
      if (event.kind !== "nodeCreated") {
        assert.ok(known.has(event.node), `${file.relative}: event for an unreported node`);
        continue;
      }
      assert.ok(!known.has(event.node), `${file.relative}: node ${event.node} reported twice`);
      if (rootNext) assert.equal(event.parent, undefined);
      else assert.ok(event.parent !== undefined && known.has(event.parent), file.relative);
      assert.equal(event.move === undefined, event.parent === undefined);
      known.add(event.node);
      rootNext = false;
    }
    compared++;
  }
  assert.ok(compared > 0);
});

test("observer/the default is none", () => {
  assert.equal(PlannerOptions.DEFAULT.observer, undefined);
});

test("observer/the first event is the root and the last is the accepted solution", () => {
  const [events, outcome] = observe(`${WOODCUTTER} ?- hasFirewood.`);
  assert.equal(outcome.kind, "success");
  const root = events[0];
  assert.ok(root.kind === "nodeCreated" && root.parent === undefined && root.move === undefined);
  assert.deepEqual(root.open.map(String), ["hasFirewood"]);
  assert.equal(events.at(-1)?.kind, "solutionAccepted");
});

test("observer/a resolve names the condition and the fact", () => {
  const [events] = observe(`${WOODCUTTER} ?- mature(?t), hasAxe.`);
  const resolves = events.flatMap((e) =>
    e.kind === "nodeCreated" && e.move?.kind === "resolved" ? [e.move] : [],
  );
  assert.ok(
    resolves.some((m) => `${m.condition}` === "mature(?t)" && `${m.fact}` === "mature(oak3)"),
  );
});

test("observer/a condition nothing supplies is selected and followed by nothing", () => {
  const [events, outcome] = observe(`${WOODCUTTER} ?- fish(jack).`);
  assert.equal(outcome.kind, "failure");
  assert.deepEqual(
    events.map((event) => event.kind),
    ["nodeCreated", "nodeExpanded", "conditionSelected"],
  );
});

test("observer/an already-satisfied goal gives no events", () => {
  const [events, outcome] = observe(`${WOODCUTTER} ?- axeAvailable.`);
  assert.equal(outcome.kind, "success");
  assert.deepEqual(events, []);
});

test("observer/aborting from inside an observer cancels at the next bound check", () => {
  const signal = { aborted: false };
  const after: SearchEvent[] = [];
  const outcome = run(`${WOODCUTTER} ?- hasFirewood.`, {
    signal,
    observer: (event: SearchEvent) => {
      if (signal.aborted) after.push(event);
      if (event.kind === "nodeExpanded" && event.node === 1) signal.aborted = true;
    },
  });
  assert.ok(outcome.kind === "failure" && outcome.failureKind === "cancelled");
  assert.equal(outcome.diagnostics.nodesExpanded, 2);
  assert.ok(after.every((event) => event.kind !== "nodeExpanded"));
});

test("observer/a thrown error reaches the caller and later calls are unaffected", () => {
  const text = `${WOODCUTTER} ?- hasFirewood.`;
  const fault = new Error("observer fault");
  assert.throws(
    () =>
      run(text, {
        observer: () => {
          throw fault;
        },
      }),
    fault,
  );
  assert.equal(run(text).kind, "success");
});

test("observer/its time counts toward the timeout", () => {
  let now = 0;
  const outcome = run(`${WOODCUTTER} ?- hasFirewood.`, {
    clock: () => now,
    timeoutMs: 10,
    observer: () => {
      now += 5;
    },
  });
  assert.ok(outcome.kind === "failure" && outcome.failureKind === "timeoutReached");
});

test("observer/events are deeply frozen", () => {
  const [events] = observe(`${WOODCUTTER} ?- hasFirewood, felled(oak3).`, { maxPlanLength: 2 });
  const check = (value: unknown): void => {
    if (typeof value !== "object" || value === null) return;
    assert.ok(Object.isFrozen(value), JSON.stringify(value));
    for (const inner of Object.values(value)) check(inner);
  };
  assert.ok(events.some((event) => event.kind === "candidateRejected"));
  events.forEach(check);
});
