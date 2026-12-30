// @vitest-environment node
import { planner } from "planter";
import { expect, test, vi } from "vitest";
import { readGoal, viewWorld } from "../../src/planner/load.ts";
import { WORLDS } from "../../src/worlds/lumberjack/presets.ts";
import { failGoal, OPTIONS, planGoal, runGoal } from "../support/runs.ts";

const WORLD: string = WORLDS.lumberjack.text;

test("run/a plan comes back with its steps, states, and cost", () => {
  const result = planGoal("firewood(?t)");
  expect(result.steps.map((step) => step.text)).toEqual(["TakeAxe", "Chop(oak1)", "Split(oak1)"]);
  expect(result.steps.map((step) => step.cost)).toEqual([1, 4, 2]);
  expect(result.totalCost).toBe(7);
  expect(result.states).toHaveLength(4);
  const texts = result.states.map((facts) => facts.map((fact) => fact.text));
  expect(texts[0]).toContain("tree(oak1)");
  expect(texts[2]).toContain("log(oak1)");
  expect(texts[2]).not.toContain("tree(oak1)");
  expect(texts[3]).toContain("firewood(oak1)");
  const chop = result.steps[1];
  expect(chop.needs.map((fact) => fact.text)).toEqual(["tree(oak1)", "hasAxe"]);
  expect(chop.adds.map((fact) => fact.text)).toEqual(["log(oak1)"]);
  expect(chop.drops.map((fact) => fact.text)).toEqual(["tree(oak1)"]);
});

test("run/every call names the backward strategy, with its settings", () => {
  const plan = vi.spyOn(planner, "plan");
  try {
    runGoal("fed");
    runGoal("fed", WORLD, {
      ...OPTIONS,
      maxSelectionRevisits: 2,
      branchOverTiedConditions: true,
    });
    const strategies = plan.mock.calls.map(([, , , options]) => options?.strategy);
    expect(strategies).toEqual([
      expect.objectContaining({ kind: "backward", branchOverTiedConditions: false }),
      expect.objectContaining({
        kind: "backward",
        maxSelectionRevisits: 2,
        branchOverTiedConditions: true,
      }),
    ]);
  } finally {
    plan.mockRestore();
  }
});

test("run/conditions joined by commas are planned together", () => {
  const { states } = planGoal("fireLit, firewood(?t)");
  const last = states[states.length - 1].map((fact) => fact.functor);
  expect(last).toContain("fireLit");
  expect(last).toContain("firewood");
});

test("run/an already satisfied goal needs no steps", () => {
  const result = planGoal("tree(?t)");
  expect(result.steps).toEqual([]);
  expect(result.states).toHaveLength(1);
  expect(result.totalCost).toBe(0);
  expect(result.diagnostics.nodesExpanded).toBe(0);
});

test("run/world errors keep the loader's kind and position", () => {
  expect(runGoal("a", "a.\nb(X, .")).toMatchObject({
    kind: "worldErrors",
    errors: [{ kind: "unexpectedToken", line: 2, column: 6 }],
  });
  const semantic = runGoal("a", "operator A needs b adds c(?x).\noperator B needs b adds d(?y).");
  expect(semantic.kind === "worldErrors" && semantic.errors.map((error) => error.line)).toEqual([
    1, 2,
  ]);
});

test("run/a goal that stops too soon is reported just after what was typed", () => {
  expect(runGoal("firewood(")).toMatchObject({
    kind: "goalErrors",
    errors: [{ line: 1, column: 10, message: "the goal ends before it is complete" }],
  });
});

test("run/goal error columns count from what was typed, with or without the marker", () => {
  for (const goal of ["fed, !", "?- fed, !"]) {
    const reading = readGoal(goal);
    expect(reading.ok ? [] : reading.errors).toMatchObject([
      { kind: "unexpectedCharacter", line: 1, column: goal.length },
    ]);
  }
  const second = readGoal("fed,\n!");
  expect(second.ok ? [] : second.errors).toMatchObject([{ line: 2, column: 1 }]);
});

test("run/the marker, the period, and a comment are all optional", () => {
  for (const goal of [
    "fed",
    "?- fed",
    "fed.",
    "?- fed.",
    "  fed  ",
    "fed // supper",
    "supper ?- fed",
  ]) {
    expect(readGoal(goal).ok, goal).toBe(true);
  }
});

test("run/a goal field holding anything but one goal is rejected", () => {
  for (const goal of ["fed. tree(birch1)", "fed. operator A adds b", "?- fed. ?- fireLit."]) {
    expect(runGoal(goal).kind, goal).toBe("goalErrors");
  }
  for (const goal of ["  ", ".", "?- ."]) {
    expect(runGoal(goal)).toMatchObject({ kind: "goalErrors", errors: [{ kind: "emptyGoal" }] });
  }
});

test("run/a world with goals of its own does not clash with the goal field", () => {
  const world = `${WORLD}\nwarm ?- fireLit.\nsupper ?- fed.`;
  expect(planGoal("firewood(?t)", world).totalCost).toBe(7);
  const view = viewWorld(world);
  expect(view.ok && view.goals).toEqual([
    { name: "warm", text: "fireLit" },
    { name: "supper", text: "fed" },
  ]);
});

/** A world that counts, with a goal of its own that compares. */
const COUNTING = `ammo(2). hp(goblin, 5).
operator Shoot needs hp(goblin, ?h), ammo(?a), ?a >= 1 adds hp(goblin, ?h - 3), ammo(?a - 1) drops hp(goblin, ?h), ammo(?a).
down ?- hp(goblin, ?h), ?h <= 0.`;

test("run/a world that compares or computes is refused, naming the operator", () => {
  const result = failGoal("ammo(1)", COUNTING);
  expect(result).toMatchObject({
    failureKind: "strategyCannotHandleModel",
    refusedNumbers: { operator: "Shoot" },
    diagnostics: { nodesExpanded: 0, nodesCreated: 0 },
  });
  expect(structuredClone(result)).toEqual(result);
  expect(failGoal("fish(jack)").refusedNumbers).toBeNull();
});

test("run/a goal that compares is refused as the goal", () => {
  const goal = "hp(goblin, ?h), ?h <= 0";
  expect(failGoal(goal, "hp(goblin, 5).")).toMatchObject({
    failureKind: "strategyCannotHandleModel",
    refusedNumbers: { operator: null },
  });
});

test("run/a comparison in a goal is kept, in the world's goals and in the goal field", () => {
  const view = viewWorld(COUNTING);
  expect(view.ok && view.goals).toEqual([{ name: "down", text: "hp(goblin, ?h), ?h <= 0" }]);
  const alone = readGoal("1 < 2");
  expect(alone.ok && alone.goal.comparisons).toHaveLength(1);
});

test("run/each reachable failure kind is reported as the planner gave it", () => {
  expect(failGoal("fish(jack)")).toMatchObject({
    failureKind: "searchExhausted",
    ungrounded: null,
    diagnostics: { nodesExpanded: 1 },
  });
  const capped = failGoal("firewood(?t)", WORLD, { ...OPTIONS, maxIterations: 2 });
  expect(capped.failureKind).toBe("iterationLimitReached");
  expect(capped.diagnostics.nodesExpanded).toBe(2);
  expect(capped.diagnostics.closestGoalSet.length).toBeGreaterThan(0);
  const open = "hasMap.\noperator Explore(?to) needs hasMap adds visited(?to).";
  expect(failGoal("visited(?somewhere)", open)).toMatchObject({
    failureKind: "ungroundPlanStep",
    ungrounded: { operator: "Explore", symbol: "?to" },
  });
});

/** A world whose limit is false: `Copy` adds the robot's new place and keeps the old one. */
const COPYING = `at(robot, hall). closed(hall, lab).
limit 1 at(robot, ?room).
operator Open(?from, ?to) needs at(robot, ?from), closed(?from, ?to) adds door(?from, ?to) drops closed(?from, ?to).
operator Copy(?from, ?to) needs at(robot, ?from), door(?from, ?to) adds at(robot, ?to).`;

test("run/a limit a plan breaks is reported with the facts and the step", () => {
  const result = failGoal("at(robot, lab)", COPYING);
  expect(result).toMatchObject({
    failureKind: "limitBroken",
    impossibleBy: null,
    falseLimit: {
      limit: "limit 1 at(robot, ?room)",
      after: { number: 2, step: "Copy(hall, lab)" },
    },
  });
  expect(result.falseLimit?.facts.map((fact) => fact.text)).toEqual([
    "at(robot, hall)",
    "at(robot, lab)",
  ]);
  expect(structuredClone(result)).toEqual(result);
});

test("run/a limit the start facts break is reported before any search", () => {
  const result = failGoal("at(robot, lab)", `${COPYING}\nat(robot, attic).`);
  expect(result).toMatchObject({
    failureKind: "limitBroken",
    falseLimit: { after: null },
    diagnostics: { nodesExpanded: 0 },
  });
});

/** `Fill` adds `done`,`p(a)` and `p(b)`: a goal of `done` and `n` open `p` conditions has 3^n children. */
const FILL_WORLD = "operator Fill adds done, p(a), p(b).";
const fillGoal = (n: number): string =>
  ["done", ...Array.from({ length: n }, (_, i) => `p(?v${i + 1})`)].join(", ");

test("run/every outcome reports the nodes the search created", () => {
  expect(planGoal("tree(?t)").diagnostics.nodesCreated).toBe(0);
  const plan = planGoal("firewood(?t)");
  expect(plan.diagnostics.nodesCreated).toBeGreaterThanOrEqual(plan.diagnostics.nodesExpanded);
  expect(plan.diagnostics.nodesCreated).toBeGreaterThan(0);
  const exhausted = failGoal("fish(jack)");
  expect(exhausted.diagnostics.nodesCreated).toBe(1);
  const capped = failGoal("firewood(?t)", WORLD, { ...OPTIONS, maxIterations: 2 });
  expect(capped.diagnostics.nodesCreated).toBeGreaterThanOrEqual(2);
});

test("run/the created-node limit is reported as the planner gave it", () => {
  // 3^5 = 243 children and 244 nodes in all: the library default stops nothing here.
  const small = planGoal(fillGoal(5), FILL_WORLD);
  expect(small.steps.map((step) => step.text)).toEqual(["Fill"]);
  expect(small.diagnostics).toMatchObject({ nodesExpanded: 2, nodesCreated: 244 });

  // 3^12 = 531,441 children: the default limit of 200,000 stops the one expansion.
  const limited = failGoal(fillGoal(12), FILL_WORLD);
  expect(limited).toMatchObject({
    failureKind: "nodeLimitReached",
    ungrounded: null,
    diagnostics: { nodesExpanded: 1, nodesCreated: 200_000 },
  });
  expect(structuredClone(limited)).toEqual(limited);
}, 60_000);

test("run/the plan length limit and rejected options reach the planner", () => {
  const short = failGoal("firewood(?t)", WORLD, { ...OPTIONS, maxPlanLength: 2 });
  expect(short.diagnostics.planLengthBoundPruned).toBe(true);
  expect(runGoal("fed", WORLD, { ...OPTIONS, maxIterations: -1 }).kind).toBe("optionsError");
});

test("run/every kind of result survives structured cloning", () => {
  const results = [
    planGoal("fed"),
    planGoal("tree(?t)"),
    failGoal("fish(jack)"),
    failGoal("firewood(?t)", WORLD, { ...OPTIONS, maxIterations: 2 }),
    runGoal("firewood("),
    runGoal("fed", "a"),
  ];
  for (const result of results) expect(structuredClone(result)).toEqual(result);
});

test("run/facts keep the quotes the language needs", () => {
  const view = viewWorld('named("Old Tom"). size("42"). size(42).');
  expect(view.ok && view.initial.map((fact) => fact.text)).toEqual([
    'named("Old Tom")',
    'size("42")',
    "size(42)",
  ]);
});
