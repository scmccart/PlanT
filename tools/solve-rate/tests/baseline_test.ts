/**
 * The `baseline` command as a function (openspec change `solve-rate-yardstick`, design decisions
 * 6, 8, and 14): the options each planning call gets, which goals are planned, the bytes of a
 * baseline file, and what happens to a plan that cannot be right.
 *
 * Every expected goal list is worked out from the worlds' tables in `support.ts`.
 */

import assert from "node:assert/strict";
import { test } from "node:test";
import { planner } from "../../../typescript/src/mod.ts";
import { baselineFixture, optionsFor, serializeBaseline } from "../src/baseline.ts";
import { STRATEGY_NAMES } from "../src/configuration.ts";
import type { WorldId } from "../src/violation.ts";
import { World } from "../src/world.ts";
import {
  boundsText,
  configurationsText,
  ERRANDS_BASELINE,
  ERRANDS_FILES,
  entry,
  measured,
} from "./baseline_support.ts";
import {
  ERRANDS_FOLDED,
  ERRANDS_STOCKED,
  type Files,
  LAMP_PLAIN,
  type Layout,
  NAPS_PLAIN,
  snapshotOf,
} from "./support.ts";

const decoder = new TextDecoder();

/** The files `baseline` would write over `layout`, by path, as text. */
function written(layout: Layout): Record<string, string> {
  return Object.fromEntries(
    baselineFixture(snapshotOf(layout)).writes.map((write) => [
      write.path,
      decoder.decode(write.bytes),
    ]),
  );
}

/** The one-world layout of `world`, under the configurations and bounds given. */
function one(name: string, world: string, configurations?: string, bounds?: string): Layout {
  return measured({ "one-type": { [`${name}.plant`]: world } }, configurations, bounds);
}

const ERRANDS_PATH = "errand-type/errands.plain.baseline.json";

test("the default configuration gets the two bounds and no other option", () => {
  const made = optionsFor(
    { maxIterations: 7, maxNodesCreated: 9 },
    { name: "default", options: {} },
  );
  const bare = planner.PlannerOptions.create({ maxIterations: 7, maxNodesCreated: 9 });
  assert.ok(made.ok && bare.ok);
  // Every field, the timeout, the signal, and the strategy among them.
  assert.deepEqual({ ...made.options }, { ...bare.value });
  assert.equal(made.options.maxIterations, 7);
  assert.equal(made.options.maxNodesCreated, 9);
  assert.equal(made.options.timeoutMs, undefined);
  assert.equal(made.options.signal, undefined);
  assert.equal(made.options.maxPlanLength, undefined);
  assert.equal(made.options.strategy.kind, "forward");
});

test("a configuration's options are added to the two bounds, and nothing else", () => {
  const made = optionsFor(
    { maxIterations: 7, maxNodesCreated: 9 },
    {
      name: "all",
      options: { strategy: "backward", maxPlanLength: 3, branchOverTiedConditions: true },
    },
  );
  const expected = planner.PlannerOptions.create({
    maxIterations: 7,
    maxNodesCreated: 9,
    maxPlanLength: 3,
    strategy: planner.PlanningStrategy.backward({ branchOverTiedConditions: true }),
  });
  assert.ok(made.ok && expected.ok);
  assert.deepEqual({ ...made.options }, { ...expected.value });
  // The planner ignores an option it does not know, so say what reached it.
  const { strategy } = made.options;
  assert.ok(strategy.kind === "backward" && strategy.branchOverTiedConditions);
});

test("each strategy a configuration names is the one that runs", () => {
  for (const strategy of STRATEGY_NAMES) {
    const made = optionsFor(
      { maxIterations: 7, maxNodesCreated: 9 },
      { name: "named", options: { strategy } },
    );
    assert.ok(made.ok);
    assert.equal(made.options.strategy.kind, strategy);
  }
});

test("each bound reaches the planning call: one too small makes every goal fail", async (t) => {
  // The other bound stays wide, and both port defaults (20,000 and 200,000) would solve them all.
  const cases: readonly (readonly [string, string])[] = [
    ["no iterations", boundsText(0, 100_000)],
    ["no created nodes", boundsText(1000, 0)],
    ["room for the root only", boundsText(1000, 1)],
  ];
  for (const [name, bounds] of cases) {
    await t.test(name, () => {
      const layout = measured(undefined, undefined, bounds);
      const result = baselineFixture(snapshotOf(layout));
      assert.deepEqual(result.violations, []);
      assert.deepEqual(
        result.runs.map(({ planned, solved }) => ({ planned, solved })),
        [{ planned: 6, solved: 0 }],
      );
      assert.equal(
        written(layout)[ERRANDS_PATH],
        '{ "world": "errands.plain", "solved": {\n  "default": []\n} }\n',
      );
    });
  }
});

test("the baseline of a small world, byte for byte: LF, one newline at the end", () => {
  const result = baselineFixture(snapshotOf(measured()));
  assert.deepEqual(result.violations, []);
  assert.deepEqual(result.runs, [
    {
      world: { type: "errand-type", problem: "errands", model: "plain" },
      configuration: "default",
      planned: 6,
      solved: 3,
      refused: false,
    },
  ]);
  assert.deepEqual(written(measured()), { [ERRANDS_PATH]: ERRANDS_BASELINE });
  assert.equal(result.unchanged, 0);
});

test("an empty list is written as [] on its configuration's line", () => {
  assert.equal(
    serializeBaseline("w.plain", [
      { configuration: "default", goals: [] },
      { configuration: "other", goals: [["a"]] },
    ]),
    '{ "world": "w.plain", "solved": {\n  "default": [],\n  "other": [\n    ["a"]\n  ]\n} }\n',
  );
});

test("the goals are listed in the reference's order, which follows the pool", () => {
  // Pool `fed, shop, home`: the same world facts as ERRANDS with another pool order.
  assert.equal(
    written(one("errands.plain", ERRANDS_FOLDED))["one-type/errands.plain.baseline.json"],
    '{ "world": "errands.plain", "solved": {\n  "default": [\n    ["fed"],\n    ["shop"],\n    ["fed", "shop"]\n  ]\n} }\n',
  );
});

test("a goal that holds at the start is not planned and not listed", () => {
  // STOCKED: `home`, `fed`, and `home, fed` hold at the start, so 4 of 7 goals are planned, and
  // `shop` and `shop, fed` are the solvable ones.
  const layout = one("errands.plain", ERRANDS_STOCKED);
  const result = baselineFixture(snapshotOf(layout));
  assert.deepEqual(
    result.runs.map(({ planned, solved }) => ({ planned, solved })),
    [{ planned: 4, solved: 2 }],
  );
  assert.equal(
    written(layout)["one-type/errands.plain.baseline.json"],
    '{ "world": "errands.plain", "solved": {\n  "default": [\n    ["shop"],\n    ["shop", "fed"]\n  ]\n} }\n',
  );
});

test("a goal reached only by steps of cost zero is planned and solved", () => {
  assert.equal(
    written(one("naps.plain", NAPS_PLAIN))["one-type/naps.plain.baseline.json"],
    '{ "world": "naps.plain", "solved": {\n  "default": [\n    ["up"]\n  ]\n} }\n',
  );
});

test("two runs give the same bytes", () => {
  const layout = measured({
    "errand-type": ERRANDS_FILES,
    "lamp-type": { "lamp.plain.plant": LAMP_PLAIN },
  });
  const first = written(layout);
  assert.deepEqual(Object.keys(first), [ERRANDS_PATH, "lamp-type/lamp.plain.baseline.json"]);
  assert.deepEqual(written(layout), first);
});

test("a current baseline is left alone, and one that differs in any byte is rewritten", async (t) => {
  const withBaseline = (text: string): Layout =>
    measured({ "errand-type": { ...ERRANDS_FILES, "errands.plain.baseline.json": text } });
  await t.test("current", () => {
    const result = baselineFixture(snapshotOf(withBaseline(ERRANDS_BASELINE)));
    assert.deepEqual(result.writes, []);
    assert.equal(result.unchanged, 1);
  });
  const stale: readonly (readonly [string, string])[] = [
    ["CRLF line endings", ERRANDS_BASELINE.replaceAll("\n", "\r\n")],
    ["no final newline", ERRANDS_BASELINE.trimEnd()],
    ["a goal too few", ERRANDS_BASELINE.replace('    ["fed"],\n', "")],
  ];
  for (const [name, text] of stale) {
    await t.test(name, () => {
      assert.deepEqual(written(withBaseline(text)), { [ERRANDS_PATH]: ERRANDS_BASELINE });
    });
  }
});

// `short` allows one step: `shop` is solved by Taxi (cost 10, above the least cost of 3, which is
// allowed), and `fed` needs a travel step and Buy.
const WITH_SHORT: string = configurationsText(
  entry("default"),
  entry("short", '{ "maxPlanLength": 1 }'),
  entry("again"),
);

const ALL_THREE = '    ["shop"],\n    ["fed"],\n    ["shop", "fed"]\n  ]';
const ERRANDS_THREE = `{ "world": "errands.plain", "solved": {
  "default": [
${ALL_THREE},
  "short": [
    ["shop"]
  ],
  "again": [
${ALL_THREE}
} }
`;

test("a configuration's options are set for its calls only, under its name, in order", () => {
  const layout = measured(undefined, WITH_SHORT);
  const result = baselineFixture(snapshotOf(layout));
  assert.deepEqual(result.violations, []);
  assert.deepEqual(
    result.runs.map(({ configuration, planned, solved }) => [configuration, planned, solved]),
    [
      ["default", 6, 3],
      ["short", 6, 1],
      ["again", 6, 3],
    ],
  );
  // `again` sets nothing and follows `short`: it solves what `default` solves.
  assert.deepEqual(written(layout), { [ERRANDS_PATH]: ERRANDS_THREE });
});

test("a configuration's options do not carry into the next world", () => {
  // `errands` is planned first for every configuration, then `later`, a second copy of it.
  const layout = measured(
    {
      "errand-type": ERRANDS_FILES,
      "later-type": { "errands.plain.plant": ERRANDS_FILES["errands.plain.plant"] },
    },
    WITH_SHORT,
  );
  const files = written(layout);
  assert.equal(files["later-type/errands.plain.baseline.json"], ERRANDS_THREE);
  assert.equal(files[ERRANDS_PATH], ERRANDS_THREE);
});

test("a world that breaks a rule gets no baseline, and the sound worlds get theirs", () => {
  const layout = measured({
    "broken-type": { "broken.plain.plant": "nonsense (\n" },
    "errand-type": ERRANDS_FILES,
  });
  const result = baselineFixture(snapshotOf(layout));
  assert.deepEqual(
    result.violations.map((violation) => violation.rule),
    ["worldDoesNotLoad"],
  );
  assert.deepEqual(written(layout), { [ERRANDS_PATH]: ERRANDS_BASELINE });
});

// The next tests inject faults. The oracle and the planner agree on every world a test can write,
// so a plan the reference contradicts is made by giving one of them a different question, or by
// replacing the plan's validation, for the length of one test. No production code changes.

type Measured = ReturnType<World["measuredGoals"]>;
type TestContext = Parameters<NonNullable<Parameters<typeof test>[0]>>[0];

/**
 * Makes the planner be asked other conditions than the reference was built from: the first call
 * of `measuredGoals` on a world (the oracle's) is real, and each later one (`baseline`'s) gives
 * the goal at each position in `swaps` the conditions of the goal at the position it maps to.
 */
function askPlannerOther(t: TestContext, swaps: ReadonlyMap<number, number>): void {
  const real = World.prototype.measuredGoals;
  const asked = new WeakSet<World>();
  t.mock.method(World.prototype, "measuredGoals", function (this: World): Measured {
    const goals: Measured = real.call(this);
    if (!asked.has(this)) {
      asked.add(this);
      return goals;
    }
    return goals.map((goal, position) => {
      const from = swaps.get(position);
      return from === undefined ? goal : { ...goal, conditions: goals[from].conditions };
    });
  });
}

const ERRANDS_ID: WorldId = { type: "errand-type", problem: "errands", model: "plain" };
const WITH_LAMP: Readonly<Record<string, Files>> = {
  "errand-type": ERRANDS_FILES,
  "lamp-type": { "lamp.plain.plant": LAMP_PLAIN },
};

test("a plan for an impossible goal is a violation, and that world gets no file", (t) => {
  // Position 3 is `shop, home`, impossible; the planner is asked `shop` for it.
  askPlannerOther(t, new Map([[3, 0]]));
  const result = baselineFixture(snapshotOf(measured()));
  assert.deepEqual(result.violations, [
    {
      rule: "planForImpossibleGoal",
      world: ERRANDS_ID,
      configuration: "default",
      goal: ["shop", "home"],
    },
  ]);
  assert.deepEqual(result.writes, []);
});

test("a plan below the least cost is a violation, and that world gets no file", (t) => {
  // Position 2 is `fed`, least cost 7; the planner is asked `shop`, whose plan costs less.
  askPlannerOther(t, new Map([[2, 0]]));
  const result = baselineFixture(snapshotOf(measured()));
  assert.deepEqual(result.violations, [
    {
      rule: "planBelowLeastCost",
      world: ERRANDS_ID,
      configuration: "default",
      goal: ["fed"],
      cost: 3,
      leastCost: 7,
    },
  ]);
  assert.deepEqual(result.writes, []);
});

/** Every strategy, and `forward` with a length limit no plan here reaches. */
const EACH_STRATEGY = configurationsText(
  entry("default"),
  entry("forward-fast", '{ "strategy": "forwardFast" }'),
  entry("backward", '{ "strategy": "backward" }'),
  entry("long", '{ "maxPlanLength": 9 }'),
);

test("a plan above the least cost is a violation where the strategy is forward", (t) => {
  // Position 0 is `shop`, least cost 3; the planner is asked `fed`, whose plan costs 7.
  askPlannerOther(t, new Map([[0, 2]]));
  const result = baselineFixture(snapshotOf(measured(undefined, EACH_STRATEGY)));
  assert.deepEqual(result.violations, [
    {
      rule: "planAboveLeastCost",
      world: ERRANDS_ID,
      configuration: "default",
      goal: ["shop"],
      cost: 7,
      leastCost: 3,
    },
  ]);
  assert.deepEqual(result.writes, []);
});

test("a solvable goal reported as exhausted is a violation under every strategy", (t) => {
  // Position 0 is `shop`, solvable; the planner is asked `shop, home`, which has no plan.
  askPlannerOther(t, new Map([[0, 3]]));
  const result = baselineFixture(snapshotOf(measured(undefined, EACH_STRATEGY)));
  assert.deepEqual(
    result.violations,
    ["default", "forward-fast", "backward"].map((configuration) => ({
      rule: "solvableGoalExhausted",
      world: ERRANDS_ID,
      configuration,
      goal: ["shop"],
    })),
  );
  assert.deepEqual(result.writes, []);
});

test("an invalid plan is a violation for each goal, and only its world gets no file", (t) => {
  const real = planner.Plan.prototype.validate;
  t.mock.method(
    planner.Plan.prototype,
    "validate",
    function (this: planner.Plan, ...args: Parameters<planner.Plan["validate"]>) {
      // Only the errands goals that have a step from home are called invalid.
      return this.steps.some((step) => String(step).startsWith("Switch"))
        ? real.apply(this, args)
        : ({ kind: "goalNotSatisfied" } as ReturnType<planner.Plan["validate"]>);
    },
  );
  const result = baselineFixture(snapshotOf(measured(WITH_LAMP)));
  assert.deepEqual(
    result.violations.map((violation) =>
      violation.rule === "invalidPlanReturned" ? [violation.goal, violation.detail] : violation,
    ),
    [
      [["shop"], "goalNotSatisfied"],
      [["fed"], "goalNotSatisfied"],
      [["shop", "fed"], "goalNotSatisfied"],
    ],
  );
  assert.deepEqual(
    result.writes.map((write) => write.path),
    ["lamp-type/lamp.plain.baseline.json"],
  );
});

test("a contradiction under a later configuration also holds back the world's file", (t) => {
  // Only `long` (second) allows the two steps the swapped question needs.
  askPlannerOther(t, new Map([[3, 2]]));
  const configurations = configurationsText(
    entry("default", "{}"),
    entry("long", '{ "maxPlanLength": 9 }'),
  );
  const result = baselineFixture(snapshotOf(measured(undefined, configurations)));
  assert.deepEqual(
    result.violations.map((violation) => violation.rule),
    ["planForImpossibleGoal", "planForImpossibleGoal"],
  );
  assert.deepEqual(result.writes, []);
});

/** A counter that Tick takes from 0 to 2, which `backward` cannot plan. */
const COUNT = [
  "n(0).",
  "operator Tick needs n(?x), ?x < 2 adds n(?x + 1) drops n(?x).",
  "two ?- n(2).",
  "",
].join("\n");
const WITH_BACKWARD = configurationsText(
  entry("default"),
  entry("backward", '{ "strategy": "backward" }'),
);

test("a world a strategy refuses gets an empty list, and the run says it was refused", () => {
  const layout = one("count.plain", COUNT, WITH_BACKWARD);
  const { runs, violations } = baselineFixture(snapshotOf(layout));
  assert.deepEqual(
    violations.filter((violation) => violation.rule !== "missingReference"),
    [],
  );
  assert.deepEqual(
    runs.map((run) => [run.configuration, run.refused, run.solved]),
    [
      ["default", false, 1],
      ["backward", true, 0],
    ],
  );
  assert.match(written(layout)["one-type/count.plain.baseline.json"], /"backward": \[\]\n/);
});

test("a refusal of a world that holds no comparison and no sum is a violation", (t) => {
  t.mock.getter(World.prototype, "usesNumbers", () => false);
  const result = baselineFixture(snapshotOf(one("count.plain", COUNT, WITH_BACKWARD)));
  assert.deepEqual(
    result.violations.filter((violation) => violation.rule !== "missingReference"),
    [
      {
        rule: "worldRefusedWithoutNumbers",
        world: { type: "one-type", problem: "count", model: "plain" },
        configuration: "backward",
      },
    ],
  );
  assert.deepEqual(result.writes, []);
});

test("a world uses numbers when an operator compares or computes, and not when a fact holds one", () => {
  const uses = (operator: string): boolean => {
    const loaded = World.load(`n(0).\n${operator}\ngoal ?- n(1).`);
    if (!loaded.ok) assert.fail(JSON.stringify(loaded.error));
    return loaded.value.usesNumbers;
  };
  assert.equal(uses("operator Set needs n(?x), ?x < 1 adds n(1)."), true);
  assert.equal(uses("operator Set needs n(?x) adds n(?x + 1)."), true);
  assert.equal(uses("operator Set needs n(0) adds n(1)."), false);
});

test("a world's files are read from its own type folder", () => {
  // The same file name in two types: a current baseline in one does not stand for the other.
  const current: Files = { ...ERRANDS_FILES, "errands.plain.baseline.json": ERRANDS_BASELINE };
  const layout = measured({ "errand-type": current, "other-type": ERRANDS_FILES });
  const result = baselineFixture(snapshotOf(layout));
  assert.equal(result.unchanged, 1);
  assert.deepEqual(
    result.writes.map((write) => write.path),
    ["other-type/errands.plain.baseline.json"],
  );
});
