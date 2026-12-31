// @vitest-environment node
import { planner } from "planter";
import { afterEach, expect, test, vi } from "vitest";
import { readGoal, readWorld } from "../../src/planner/load.ts";
import { createRecorder, MAX_TRACE_NODES } from "../../src/planner/trace.ts";
import type { PlanFound, SearchTrace } from "../../src/planner/views.ts";
import { PRESETS, WORLDS } from "../../src/worlds/lumberjack/presets.ts";
import { failGoal, nodesOf, OPTIONS, optionsOf, planGoal, runGoal } from "../support/runs.ts";

afterEach(() => vi.restoreAllMocks());

function expectParentsPresent(search: SearchTrace): void {
  expect(search.passes[0].nodes[0].id).toBe(0);
  for (const { nodes } of search.passes) {
    const ids = new Set(nodes.map((node) => node.id));
    expect(nodes[0]).toMatchObject({ parent: null, move: null, alternative: false });
    for (const { id, parent } of nodes.slice(1)) {
      expect(parent !== null && ids.has(parent) && parent < id, `node ${id}`).toBe(true);
    }
  }
}

for (const preset of PRESETS) {
  test(`trace/${preset.id} comes from the one call that gave the outcome`, () => {
    const plan = vi.spyOn(planner, "plan");
    const result = runGoal(preset.goal, WORLDS[preset.world].text, optionsOf(preset));
    expect(plan).toHaveBeenCalledTimes(1);
    if (result.kind !== "success" && result.kind !== "failure") throw new Error(result.kind);
    const { search, diagnostics } = result;
    expect(search.expanded).toBe(diagnostics.nodesExpanded);
    // A goal that breaks a limit is turned down before any search.
    if (preset.id === "two-places") expect(search.passes).toEqual([]);
    else expectParentsPresent(search);
    const nodes = nodesOf(result);
    if (search.created <= MAX_TRACE_NODES) {
      expect(nodes).toHaveLength(search.created);
      const order = nodes.flatMap((node) => node.expanded ?? []).sort((a, b) => a - b);
      expect(order).toEqual(order.map((_, index) => index + 1));
      expect(order).toHaveLength(search.expanded);
    } else {
      expect(nodes).toHaveLength(MAX_TRACE_NODES);
    }
    if (result.kind === "success") expectPathMatchesPlan(result);
    else expect(search.solutionPath).toEqual([]);
  }, 60_000);
}

function expectPathMatchesPlan(result: PlanFound): void {
  const { search, steps, totalCost } = result;
  const byId = new Map(nodesOf(result).map((node) => [node.id, node]));
  const last = byId.get(search.solutionPath[search.solutionPath.length - 1]);
  expect(last).toMatchObject({ solution: { kind: "returned" }, open: [], cost: totalCost });
  const operators = search.stepNodes.map((id) => {
    const move = byId.get(id)?.move;
    return move?.kind === "regressed" ? move.operator.replace(/\(.*/, "") : null;
  });
  expect(operators).toEqual(steps.map((step) => step.operator));
}

test("trace/a node carries what the planner reported about it", () => {
  const nodes = nodesOf(planGoal("firewood(?t)"));
  expect(nodes[1]).toMatchObject({
    id: 1,
    parent: 0,
    move: { kind: "regressed", operator: "Split(?t2)", condition: { text: "firewood(?t)" } },
    cost: 2,
    estimate: 2,
    planLength: 1,
    expanded: 2,
    chosen: [{ condition: { text: "log(?t2)" }, created: 1, rejections: [] }],
  });
  expect(nodes[1].open.map((fact) => fact.text)).toEqual(["log(?t2)", "hasAxe"]);
  expect(nodes[6].move).toMatchObject({ kind: "resolved", fact: { text: "tree(oak1)" } });
  expect(nodes[7].expanded).toBeNull();
});

test("trace/variable names do not depend on what was planned before", () => {
  const first = planGoal("fed").search;
  planGoal("cabinRepaired");
  expect(planGoal("fed").search).toEqual(first);
});

test("trace/a goal's own variable keeps its name, even one that looks renamed", () => {
  const nodes = nodesOf(planGoal("firewood(?t2), log(?t)"));
  expect(nodes[0].open.map((fact) => fact.text)).toEqual(["firewood(?t2)", "log(?t)"]);
  const others = nodes[1].open.map((fact) => fact.text).join();
  expect(others).toContain("?t3");
});

test("trace/constants that print alike stay apart", () => {
  const world = 'size("42").\noperator Grow needs size("42") adds size(42).';
  const texts = nodesOf(planGoal("size(42)", world)).flatMap((node) =>
    node.open.map((fact) => fact.text),
  );
  expect(texts).toEqual(["size(42)", 'size("42")']);
});

test("trace/a satisfied goal records nothing", () => {
  expect(planGoal("tree(?t)").search).toEqual({
    passes: [],
    created: 0,
    expanded: 0,
    solutionPath: [],
    stepNodes: [],
  });
});

test("trace/leaving nodes out keeps the path to the plan and reports the total", () => {
  const world = readWorld(WORLDS.lumberjack.text);
  const goal = readGoal("fed");
  if (!world.ok || !goal.ok) throw new Error("does not load");
  const recorder = createRecorder();
  const options = planner.PlannerOptions.create({
    strategy: planner.PlanningStrategy.backward(),
    observer: recorder.observe,
  });
  if (!options.ok) throw new Error("bad options");
  planner.plan(world.document.state, world.document.schemas, goal.goal, options.value);
  const whole = recorder.trace();
  const few = recorder.trace(whole.solutionPath.length + 1);
  expect(few.passes[0].nodes).toHaveLength(whole.solutionPath.length + 1);
  expect(few.created).toBe(whole.passes[0].nodes.length);
  expect(few.expanded).toBe(whole.expanded);
  expect(few.solutionPath).toEqual(whole.solutionPath);
  expectParentsPresent(few);
  const ids = few.passes[0].nodes.map((node) => node.id);
  for (const id of few.solutionPath) expect(ids).toContain(id);
  // Even a limit below the path's own length keeps the path.
  expect(recorder.trace(1).passes[0].nodes.map((node) => node.id)).toEqual(whole.solutionPath);
});

test("trace/a large pass leaves room for the others", () => {
  const { search } = failGoal("firewood(oak1)", WORLDS.walking.text, {
    ...OPTIONS,
    maxIterations: 8_000,
  });
  const [first, ...later] = search.passes;
  expect(search.passes.map((pass) => pass.maxRevisits)).toEqual([0, 1, 2, null]);
  expect(first.nodes.length).toBeGreaterThan(400);
  for (const pass of later) expect(pass.nodes.length).toBeGreaterThan(400);
  expect(search.passes.reduce((sum, pass) => sum + pass.nodes.length, 0)).toBe(MAX_TRACE_NODES);
}, 60_000);

test("trace/a move made for an alternative is marked, and only a fact-free one can be", () => {
  const nodes = nodesOf(planGoal("fed, cabinRepaired, firewood(?t)"));
  const alternatives = nodes.filter((node) => node.alternative);
  expect(alternatives.length).toBeGreaterThan(0);
  for (const node of alternatives) {
    expect(node.move?.kind).toBe("regressed");
    const parent = nodes.find((each) => each.id === node.parent);
    const tried = parent?.chosen.filter((each) => each.alternative) ?? [];
    expect(tried.map((each) => each.condition.text)).toContain(node.move?.condition.text);
  }
});

test("trace/a solution with an open value is marked as passed over", () => {
  const world = "hasMap.\noperator Explore(?to) needs hasMap adds visited(?to).";
  expect(
    nodesOf(failGoal("visited(?somewhere)", world)).map((node) => node.solution),
  ).toContainEqual({
    kind: "skipped",
    operator: "Explore",
    symbol: "?to",
  });
});

test("trace/every tied condition is recorded when the planner tries them all", () => {
  const result = runGoal("fireLit, cabinRepaired", WORLDS.lumberjack.text, {
    ...OPTIONS,
    branchOverTiedConditions: true,
  });
  if (result.kind !== "success") throw new Error(result.kind);
  const nodes = nodesOf(result);
  expect(nodes.some((node) => node.chosen.length > 1)).toBe(true);
  for (const node of nodes) {
    const children = nodes.filter((each) => each.parent === node.id).length;
    expect(node.chosen.reduce((sum, each) => sum + each.created, 0)).toBe(children);
  }
});

test("trace/an event of an unknown kind is ignored", () => {
  const { observe, trace } = createRecorder();
  observe({ kind: "somethingNew", node: 7 } as unknown as planner.SearchEvent);
  expect(trace().created).toBe(0);
});
