// Whole runs on scratch copies of the fixture held in memory, planned in this process: the summary
// is written whatever fails, it does not depend on the order calls complete in, and two
// configurations are measured apart.

import assert from "node:assert/strict";
import { test } from "node:test";
import { type FixtureSnapshot, type GoalNames, goalText, readFixture } from "./fixture.ts";
import { type Observation, type PlanningTask, planTask } from "./planning.ts";
import { type Execute, inLanes, runMeasurement, schedule } from "./run.ts";
import type { Summary } from "./summary.ts";
import { edit, failed, MemorySink, read, scratch, solved } from "./support.ts";

const inProcess: Execute = async (tasks: ReadonlyArray<PlanningTask>) => tasks.map(planTask);

const baselinePath = "borrow-and-return/smith.plain.baseline.json";

test("solve-rate/run/a sound fixture passes, and two runs give equal summaries", async () => {
  const snapshot = scratch("smith.plain", "lumberjack.plain");
  const first = new MemorySink();
  const second = new MemorySink();
  assert.deepEqual(await runMeasurement(snapshot, inProcess, first), []);
  assert.deepEqual(await runMeasurement(snapshot, inProcess, second), []);
  assert.ok(first.text !== undefined);
  assert.equal(first.text, second.text);
  const [only] = (JSON.parse(first.text) as Summary).configurations;
  assert.ok(only.totals.nodesCreated > 0, "node counts are in the summary");
});

test("solve-rate/run/the summary does not depend on completion order", async () => {
  const snapshot = scratch("smith.plain", "lumberjack.plain", "tactics-m.plain");
  const completed: number[] = [];
  // Every task is in flight at once, and the later a task starts the sooner it finishes.
  const backwards: Execute = (tasks: ReadonlyArray<PlanningTask>) =>
    inLanes([...tasks.entries()], tasks.length, async ([position, task]) => {
      for (let turn = position; turn < tasks.length; turn++) {
        await new Promise((resume) => setImmediate(resume));
      }
      completed.push(position);
      return planTask(task);
    });
  const forwards = new MemorySink();
  const reversed = new MemorySink();
  assert.deepEqual(await runMeasurement(snapshot, inProcess, forwards), []);
  assert.deepEqual(await runMeasurement(snapshot, backwards, reversed), []);
  // Three worlds under three configurations.
  assert.deepEqual(completed, [8, 7, 6, 5, 4, 3, 2, 1, 0]);
  assert.equal(reversed.text, forwards.text);
});

test("solve-rate/run/lanes are limited and results keep the order of the items", async () => {
  let running = 0;
  let most = 0;
  const results = await inLanes([30, 10, 20, 0, 5], 2, async (turns) => {
    most = Math.max(most, ++running);
    for (let turn = 0; turn < turns; turn++) await Promise.resolve();
    running -= 1;
    return turns;
  });
  assert.deepEqual(results, [30, 10, 20, 0, 5]);
  assert.equal(most, 2);
  assert.deepEqual(await inLanes([], 4, async (item: number) => item), []);
});

test("solve-rate/run/the tasks expected to run longest are planned first", () => {
  const { measurement } = readFixture(scratch("smith.plain", "lumberjack.plain"));
  assert.ok(measurement !== undefined);
  // Under `backward`, smith leaves 31 planned goals out of its baseline and lumberjack 58.
  const backward = measurement.configurations.findIndex(({ name }) => name === "backward");
  assert.deepEqual(
    schedule(measurement)
      .filter((task) => task.configuration === backward)
      .map((task) => measurement.worlds[task.world].world),
    ["lumberjack.plain", "smith.plain"],
  );
});

test("solve-rate/run/a failing run still writes its summary", async (t) => {
  const snapshot = scratch("smith.plain");
  const recorded = read(snapshot, baselinePath);
  const passing = new MemorySink();
  assert.deepEqual(await runMeasurement(snapshot, inProcess, passing), []);

  const cases: ReadonlyArray<[string, string | undefined, RegExp]> = [
    [
      "a gained goal",
      recorded.replace(/\n {4}\[[^\n]*\],/, ""),
      /^borrow-and-return\/smith\.plain, configuration default: gained \[/,
    ],
    ["no baseline", undefined, /smith\.plain\.baseline\.json: is missing/],
    ["a baseline that does not parse", "{", /smith\.plain\.baseline\.json: malformed JSON/],
  ];
  for (const [name, baseline, expected] of cases) {
    await t.test(name, async () => {
      const sink = new MemorySink();
      const failures = await runMeasurement(
        edit(snapshot, baselinePath, baseline),
        inProcess,
        sink,
      );
      assert.equal(failures.length, 1, failures.join("\n"));
      assert.match(failures[0], expected);
      assert.equal(sink.text, passing.text);
    });
  }
});

test("solve-rate/run/a limit that costs a goal or a proof fails, naming the goal", async () => {
  // Made-up calls: the plain model solves its first goal and exhausts the others, and the model with
  // limits settles nothing.
  const costly: Execute = async (tasks: ReadonlyArray<PlanningTask>) =>
    tasks.map((task) =>
      task.goals.map((_, position) => {
        if (task.text.includes("\nlimit ")) return failed("iterationLimitReached");
        return position === 0 ? solved(6) : failed("searchExhausted");
      }),
    );
  const failures = await runMeasurement(
    scratch("keys.plain", "keys.with-limits"),
    costly,
    new MemorySink(),
  );
  const costs = failures.filter((failure) => failure.includes("the limits cost"));
  const at = "movement-with-locks/keys.with-limits, configuration default: the limits cost";
  assert.ok(costs.includes(`${at} ["hasGem"]: the plain model solves it`), costs[0]);
  assert.ok(costs.includes(`${at} ["inHall", "inVault"]: the plain model proves it impossible`));
  // The one goal solved and the 74 impossible ones, under each of three configurations.
  assert.equal(costs.length, 3 * 75);
});

test("solve-rate/run/a refusal fails the run only in a world without a comparison or a sum", async () => {
  const refusing: Execute = async (tasks: ReadonlyArray<PlanningTask>) =>
    tasks.map((task) => task.goals.map(() => failed("strategyCannotHandleModel", 0, 0)));
  const refusals = async (name: string): Promise<string[]> =>
    (await runMeasurement(scratch(name), refusing, new MemorySink())).filter((failure) =>
      failure.includes("the strategy refuses the world"),
    );
  assert.deepEqual(await refusals("skirmish.plain"), []);
  // The other model lists its levels as facts, so it gives no strategy a reason to refuse it.
  assert.deepEqual(
    await refusals("skirmish.levels-as-facts"),
    ["default", "forward-fast", "backward"].map(
      (name) =>
        `counting-and-thresholds/skirmish.levels-as-facts, configuration ${name}: the strategy ` +
        "refuses the world, which holds neither a comparison nor a sum",
    ),
  );
});

test("solve-rate/run/backward refuses the skirmish and no other strategy does", async () => {
  const sink = new MemorySink();
  assert.deepEqual(await runMeasurement(scratch("skirmish.plain"), inProcess, sink), []);
  const summary = JSON.parse(sink.text ?? "") as Summary;
  assert.deepEqual(
    summary.configurations.map((c) => [c.configuration, c.worlds[0].refused, c.totals.measured]),
    [
      ["default", false, 41],
      ["forward-fast", false, 41],
      ["backward", true, 0],
    ],
  );
});

test("solve-rate/run/a fixture that cannot be measured leaves no summary", async () => {
  const sink = new MemorySink();
  sink.write("from an earlier run");
  const broken = edit(scratch("smith.plain"), "bounds.json", "{}");
  const failures = await runMeasurement(broken, inProcess, sink);
  assert.match(failures[0], /^bounds\.json: /);
  assert.equal(sink.text, undefined);
});

const planned = new Map<string, Observation[]>();

/** {@link planTask}, once for each distinct task: the two-configuration test repeats its calls. */
function planOnce(task: PlanningTask): Observation[] {
  const key = JSON.stringify(task);
  const calls = planned.get(key) ?? planTask(task);
  planned.set(key, calls);
  return calls;
}

const remembered: Execute = async (tasks: ReadonlyArray<PlanningTask>) => tasks.map(planOnce);

/** The goals each of the two configurations solves, by world, found by planning them. */
function solvedSets(snapshot: FixtureSnapshot): Map<string, [GoalNames[], GoalNames[]]> {
  const { measurement } = readFixture(snapshot);
  assert.ok(measurement !== undefined);
  const found = new Map<string, [GoalNames[], GoalNames[]]>();
  for (const world of measurement.worlds) {
    const goals = world.goals
      .filter((entry) => entry.answer !== "holdsAtStart")
      .map((entry) => entry.goal);
    const [first, second] = measurement.configurations.map(({ options }) => {
      const calls = planOnce({
        text: world.text,
        goals,
        options: { ...measurement.bounds, ...options },
      });
      return goals.filter((_, index) => calls[index].kind === "solved");
    });
    found.set(`${world.type}/${world.world}`, [first, second]);
  }
  return found;
}

test("solve-rate/run/two configurations are measured and pinned apart", async (t) => {
  const two = edit(
    scratch("smith.plain", "kitchen.plain"),
    "configurations.json",
    `{ "configurations": [
      { "name": "default", "options": {} },
      { "name": "branch-over-ties", "options": { "strategy": "backward", "branchOverTiedConditions": true } }
    ] }`,
  );
  const sets = solvedSets(two);
  let snapshot = two;
  for (const [path, [first, second]] of sets) {
    const world = path.split("/")[1];
    const solved = { default: first, "branch-over-ties": second };
    snapshot = edit(snapshot, `${path}.baseline.json`, JSON.stringify({ world, solved }));
  }
  const smith = sets.get("borrow-and-return/smith.plain");
  assert.ok(smith !== undefined);
  const [byDefault, byTies] = smith;
  const ties = new Set(byTies.map(goalText));
  const defaultOnly = byDefault.find((goal) => !ties.has(goalText(goal)));
  assert.ok(defaultOnly !== undefined, "smith has a goal only `default` solves");

  const sink = new MemorySink();
  assert.deepEqual(await runMeasurement(snapshot, remembered, sink), []);
  assert.ok(sink.text !== undefined);
  const summary = JSON.parse(sink.text) as Summary;

  await t.test("the summary has a section for each configuration", () => {
    assert.deepEqual(
      summary.configurations.map((c) => [c.configuration, c.options]),
      [
        ["default", {}],
        ["branch-over-ties", { strategy: "backward", branchOverTiedConditions: true }],
      ],
    );
    for (const [c, configuration] of summary.configurations.entries()) {
      for (const world of configuration.worlds) {
        const expected = sets.get(`${world.type}/${world.world}`)?.[c].length;
        assert.equal(world.solved, expected, `${configuration.configuration} ${world.world}`);
      }
    }
  });

  await t.test("comparisons cover each type and the totals, over goals both solved", () => {
    const both = (path: string): number => {
      const [first, second] = sets.get(path) ?? [[], []];
      const keys = new Set(second.map(goalText));
      return first.filter((goal) => keys.has(goalText(goal))).length;
    };
    const smithBoth = both("borrow-and-return/smith.plain");
    const kitchenBoth = both("restore-and-toggle/kitchen.plain");
    assert.deepEqual(
      summary.comparisons.map((c) => [c.type, c.solvedByEvery]),
      [
        ["borrow-and-return", smithBoth],
        ["restore-and-toggle", kitchenBoth],
        [null, smithBoth + kitchenBoth],
      ],
    );
    assert.ok(smithBoth > 0 && smithBoth < byDefault.length);
    // Over fewer goals than a configuration solved, the sum is below its whole-world count.
    const [entry] = summary.comparisons;
    for (const [c, counted] of entry.configurations.entries()) {
      const whole = summary.configurations[c].types[0].nodesExpanded;
      assert.ok(counted.nodesExpanded > 0 && counted.nodesExpanded < whole);
    }
  });

  await t.test("a goal in one configuration's baseline and not the other's", async () => {
    // Moved to the other configuration's baseline, the goal is gained by one and lost by the other.
    const path = "borrow-and-return/smith.plain.baseline.json";
    const solved = {
      default: byDefault.filter((goal) => goalText(goal) !== goalText(defaultOnly)),
      "branch-over-ties": [...byTies, defaultOnly],
    };
    const moved = edit(snapshot, path, JSON.stringify({ world: "smith.plain", solved }));
    const failures = await runMeasurement(moved, remembered, new MemorySink());
    const at = "borrow-and-return/smith.plain, configuration";
    assert.equal(failures.length, 2, failures.join("\n"));
    assert.equal(failures[0], `${at} default: gained ${goalText(defaultOnly)}`);
    assert.ok(failures[1].startsWith(`${at} branch-over-ties: lost ${goalText(defaultOnly)}: `));
  });
});
