// The summary's counts and order rules, on made-up outcomes (`fixtures/solve-rate/README.md`,
// "The summary").

import assert from "node:assert/strict";
import { test } from "node:test";
import { byName, type Measurement } from "./fixture.ts";
import { brokenAcceptance, summarise } from "./summary.ts";
import { atStart, can, cannot, failed, invalid, scratch, solved, sound, world } from "./support.ts";

const bounds = { maxIterations: 1000, maxNodesCreated: 100000 };
const byDefault = { name: "default", options: {} };
const other = {
  name: "other",
  options: { strategy: "backward", branchOverTiedConditions: true },
} as const;

const noFailures = {
  searchExhausted: 0,
  iterationLimitReached: 0,
  nodeLimitReached: 0,
  timeoutReached: 0,
  ungroundPlanStep: 0,
  strategyCannotHandleModel: 0,
  groundStepLimitReached: 0,
};

test("solve-rate/summary/a world's counts", () => {
  const goals = [
    can(["a"], 3), // solved at the least cost
    can(["b"], 3), // solved above it
    can(["c"], 3), // solvable, reported as exhausted
    can(["d"], 3), // solvable, at a bound
    cannot("e"), // exhausted
    cannot("f"), // at a bound
    atStart("g"),
    can(["h"], 3), // an invalid plan
  ];
  const outcomes = [
    solved(3, 10, 100),
    solved(4, 20, 200),
    failed("searchExhausted", 30, 300),
    failed("iterationLimitReached", 40, 400),
    failed("searchExhausted", 50, 500),
    failed("nodeLimitReached", 60, 600),
    undefined,
    invalid(70, 700),
  ];
  const measurement: Measurement = {
    bounds,
    configurations: [byDefault],
    worlds: [world("t", "p", "plain", goals)],
  };
  const summary = summarise(measurement, [[outcomes]]);
  const counts = {
    measured: 8,
    solvable: 5,
    solved: 2,
    solvedAtLeastCost: 1,
    solvableExhausted: 1,
    impossible: 2,
    impossibleReportedAsFailure: 2,
    impossibleExhausted: 1,
    invalidPlans: 1,
    failures: {
      ...noFailures,
      searchExhausted: 2,
      iterationLimitReached: 1,
      nodeLimitReached: 1,
    },
    nodesExpanded: 280,
    nodesCreated: 2800,
  };
  const [only] = summary.configurations;
  assert.deepEqual(only.worlds, [
    { world: "p.plain", type: "t", problem: "p", model: "plain", refused: false, ...counts },
  ]);
  assert.deepEqual(only.types, [{ type: "t", ...counts }]);
  assert.deepEqual(only.totals, counts);
  assert.deepEqual(only.problems, []);
  assert.deepEqual(summary.comparisons, [], "one configuration compares nothing");
  assert.deepEqual(summary.bounds, bounds);
});

test("solve-rate/summary/types and totals count plain models only", () => {
  const goals = [can(["a"], 1), cannot("b")];
  const measurement: Measurement = {
    bounds,
    configurations: [byDefault],
    worlds: [
      world("t", "p", "plain", goals),
      world("t", "p", "zeta", goals),
      world("t", "q", "plain", goals),
      world("u", "r", "plain", goals),
    ],
  };
  const calls = [solved(1, 5, 7), failed("searchExhausted", 2, 3)];
  const [only] = summarise(measurement, [[calls, calls, calls, calls]]).configurations;
  assert.equal(only.worlds.length, 4);
  assert.deepEqual(
    only.types.map((t) => [t.type, t.measured, t.solved, t.nodesCreated]),
    [
      ["t", 4, 2, 20],
      ["u", 2, 1, 10],
    ],
  );
  assert.equal(only.totals.measured, 6);
  assert.equal(only.totals.solved, 3);
  assert.equal(only.totals.nodesExpanded, 21);
  assert.equal(only.totals.failures.searchExhausted, 3);
});

test("solve-rate/summary/a problem counts shared goals only, plain first then by name", () => {
  // `m` writes the pool in another order and `z` leaves a goal out.
  const plain = world("t", "p", "plain", [
    can(["a"], 1),
    can(["b"], 1),
    cannot("c"),
    can(["a", "b"], 2),
    cannot("a", "c"),
    atStart("b", "c"),
  ]);
  const m = world("t", "p", "a-model", [
    cannot("c"),
    can(["b"], 1),
    can(["a"], 1),
    cannot("c", "a"),
    atStart("c", "b"),
    can(["b", "a"], 2),
  ]);
  const z = world("t", "p", "z-model", [can(["a"], 1), cannot("c"), cannot("a", "c")]);
  const measurement: Measurement = {
    bounds,
    configurations: [byDefault],
    worlds: [m, plain, z],
  };
  const summary = summarise(measurement, [
    [
      [
        failed("searchExhausted"),
        solved(1),
        solved(1),
        failed("nodeLimitReached"),
        undefined,
        solved(2),
      ],
      [
        solved(1),
        solved(1),
        failed("iterationLimitReached"),
        solved(2),
        failed("searchExhausted"),
        undefined,
      ],
      [solved(1), failed("searchExhausted"), failed("iterationLimitReached")],
    ],
  ]);
  assert.deepEqual(summary.configurations[0].problems, [
    {
      problem: "p",
      type: "t",
      sharedGoals: 3, // a, c, and a with c
      solvableShared: 1,
      models: [
        { model: "plain", refused: false, solved: 1, impossibleExhausted: 1, impossibleAtBound: 1 },
        {
          model: "a-model",
          refused: false,
          solved: 1,
          impossibleExhausted: 1,
          impossibleAtBound: 1,
        },
        {
          model: "z-model",
          refused: false,
          solved: 1,
          impossibleExhausted: 1,
          impossibleAtBound: 1,
        },
      ],
    },
  ]);
});

test("solve-rate/summary/the real courier problem counts the goals all four models share", () => {
  const { worlds } = sound(
    scratch(
      "courier.plain",
      "courier.go-anywhere",
      "courier.host-moves",
      "courier.travel-folded-in",
    ),
  );
  const measurement: Measurement = { bounds, configurations: [byDefault], worlds };
  const nothing = worlds.map((w) =>
    w.goals.map((goal) =>
      goal.answer === "holdsAtStart" ? undefined : failed("iterationLimitReached"),
    ),
  );
  const [only] = summarise(measurement, [nothing]).configurations;
  const [courier] = only.problems;
  // `host-moves` has seven pool goals of the ten, so 7 + 21 + 35 measured goals are shared.
  assert.equal(courier.sharedGoals, 63);
  assert.equal(courier.solvableShared, 22);
  assert.deepEqual(
    courier.models.map((model) => model.model),
    ["plain", "go-anywhere", "host-moves", "travel-folded-in"],
  );
  assert.equal(only.totals.measured, 175);
});

test("solve-rate/summary/order is by code unit, not by the order worlds are given in", () => {
  assert.equal(byName("B", "a"), -1);
  assert.equal(byName("a-b", "a0"), -1);
  const goals = [can(["a"], 1)];
  const measurement: Measurement = {
    bounds,
    configurations: [byDefault],
    worlds: [
      world("a-type", "z", "plain", goals),
      world("a-type", "z", "other", goals),
      world("b-type", "a", "plain", goals),
      world("b-type", "a", "other", goals),
    ],
  };
  const calls = [solved(1)];
  const [only] = summarise(measurement, [[calls, calls, calls, calls]]).configurations;
  assert.deepEqual(
    only.types.map((t) => t.type),
    ["a-type", "b-type"],
  );
  assert.deepEqual(
    only.problems.map((p) => [p.type, p.problem, p.models.map((m) => m.model)]),
    [
      ["a-type", "z", ["plain", "other"]],
      ["b-type", "a", ["plain", "other"]],
    ],
  );
});

test("solve-rate/summary/comparisons count the goals every configuration solved", () => {
  const goals = [can(["a"], 1), can(["b"], 1), can(["c"], 1), cannot("d")];
  const measurement: Measurement = {
    bounds,
    configurations: [byDefault, other],
    worlds: [
      world("t", "p", "plain", goals),
      world("t", "p", "zeta", goals),
      world("u", "q", "plain", goals),
    ],
  };
  const first = [solved(1, 1, 2), solved(1, 4, 8), failed("searchExhausted", 16, 32), solved(1)];
  const second = [
    solved(1, 100, 200),
    failed("searchExhausted", 400, 800),
    solved(1, 1600, 3200),
    solved(1),
  ];
  const summary = summarise(measurement, [
    [first, first, first],
    [second, second, second],
  ]);
  const entry = (type: string | null, times: number): unknown => ({
    type,
    solvable: 3 * times,
    solvedByEvery: times,
    configurations: [
      { configuration: "default", nodesExpanded: times, nodesCreated: 2 * times },
      { configuration: "other", nodesExpanded: 100 * times, nodesCreated: 200 * times },
    ],
  });
  assert.deepEqual(summary.comparisons, [entry("t", 1), entry("u", 1), entry(null, 2)]);
  assert.deepEqual(
    summary.configurations.map((c) => [c.configuration, c.options]),
    [
      ["default", {}],
      ["other", { strategy: "backward", branchOverTiedConditions: true }],
    ],
  );
});

test("solve-rate/summary/a refused world is reported apart and left out of its type and the totals", () => {
  const goals = [can(["a"], 1), cannot("b")];
  const measurement: Measurement = {
    bounds,
    configurations: [byDefault, other],
    worlds: [
      world("t", "smith", "plain", goals),
      world("t", "smith", "zeta", goals),
      world("u", "keys", "plain", goals),
    ],
  };
  const good = [solved(1), failed("searchExhausted")];
  const refusal = failed("strategyCannotHandleModel", 0, 0);
  const summary = summarise(measurement, [
    [good, good, good],
    [[refusal, refusal], good, good],
  ]);
  const [all, some] = summary.configurations;
  assert.equal(all.totals.measured, 4);

  assert.deepEqual(
    some.worlds.map((w) => [w.refused, w.measured, w.failures.strategyCannotHandleModel]),
    [
      [true, 2, 2],
      [false, 2, 0],
      [false, 2, 0],
    ],
  );
  assert.deepEqual(
    some.types.map((t) => [t.type, t.measured, t.solvable]),
    [
      ["t", 0, 0],
      ["u", 2, 1],
    ],
  );
  assert.equal(some.totals.measured, 2);
  assert.equal(some.totals.failures.strategyCannotHandleModel, 0);
  assert.deepEqual(
    some.problems[0].models.map((model) => model.refused),
    [true, false],
  );
  // The acceptance figures leave no world out, so a refusal can never pass for an answer.
  assert.equal(some.acceptance.solvable, 2);
  assert.equal(some.acceptance.solved, 1);
  assert.equal(summary.comparisons.at(-1)?.solvedByEvery, 1);
});

test("solve-rate/summary/acceptance counts the plain worlds of its problems and binds the default", () => {
  const goals = [can(["a"], 1), cannot("b")];
  const measurement: Measurement = {
    bounds,
    configurations: [byDefault, other],
    worlds: [
      world("t", "smith", "plain", goals),
      world("t", "smith", "zeta", goals),
      world("u", "keys", "plain", goals),
      world("u", "tactics-m", "plain", goals),
    ],
  };
  const good = [solved(1), failed("searchExhausted")];
  const bad = [failed("iterationLimitReached"), failed("nodeLimitReached")];
  // Every world that does not count fails both of its goals.
  const met = summarise(measurement, [
    [good, bad, good, bad],
    [bad, bad, good, bad],
  ]);
  const [passing, another] = met.configurations;
  assert.deepEqual(passing.acceptance, {
    solvable: 2,
    solved: 2,
    impossible: 2,
    impossibleExhausted: 2,
  });
  assert.equal(brokenAcceptance(passing), undefined);
  assert.equal(another.acceptance.solved, 1);
  assert.equal(brokenAcceptance(another), undefined, "only the default is bound");

  const [short] = summarise(measurement, [
    [good, good, bad, good],
    [good, good, good, good],
  ]).configurations;
  assert.match(
    brokenAcceptance(short) ?? "",
    /solves 1 of 2 solvable goals and reports 1 of 2 impossible/,
  );
});
