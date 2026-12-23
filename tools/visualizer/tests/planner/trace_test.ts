// @vitest-environment node
import { planner } from "plant";
import { afterEach, expect, test, vi } from "vitest";
import { readGoal, readWorld } from "../../src/planner/load.ts";
import { createRecorder, MAX_TRACE_NODES } from "../../src/planner/trace.ts";
import type { PlanFound, SearchTrace } from "../../src/planner/views.ts";
import { PRESETS, WORLDS } from "../../src/worlds/lumberjack/presets.ts";
import { failGoal, OPTIONS, planGoal, runGoal } from "../support/runs.ts";

afterEach(() => vi.restoreAllMocks());

function expectParentsPresent(search: SearchTrace): void {
  const ids = new Set(search.nodes.map((node) => node.id));
  expect(search.nodes[0]).toMatchObject({ id: 0, parent: null, move: null });
  for (const { id, parent } of search.nodes.slice(1)) {
    expect(parent !== null && ids.has(parent) && parent < id, `node ${id}`).toBe(true);
  }
}

for (const preset of PRESETS) {
  test(`trace/${preset.id} comes from the one call that gave the outcome`, () => {
    const plan = vi.spyOn(planner, "plan");
    const result = runGoal(preset.goal, WORLDS[preset.world].text);
    expect(plan).toHaveBeenCalledTimes(1);
    if (result.kind !== "success" && result.kind !== "failure") throw new Error(result.kind);
    const { search, diagnostics } = result;
    expect(search.expanded).toBe(diagnostics.nodesExpanded);
    expectParentsPresent(search);
    if (search.created <= MAX_TRACE_NODES) {
      expect(search.nodes).toHaveLength(search.created);
      const order = search.nodes.flatMap((node) => node.expanded ?? []).sort((a, b) => a - b);
      expect(order).toEqual(order.map((_, index) => index + 1));
      expect(order).toHaveLength(search.expanded);
    } else {
      expect(search.nodes).toHaveLength(MAX_TRACE_NODES);
    }
    if (result.kind === "success") expectPathMatchesPlan(result);
    else expect(search.solutionPath).toEqual([]);
  }, 60_000);
}

function expectPathMatchesPlan({ search, steps, totalCost }: PlanFound): void {
  const byId = new Map(search.nodes.map((node) => [node.id, node]));
  const last = byId.get(search.solutionPath[search.solutionPath.length - 1]);
  expect(last).toMatchObject({ solution: { kind: "returned" }, open: [], cost: totalCost });
  const operators = search.stepNodes.map((id) => {
    const move = byId.get(id)?.move;
    return move?.kind === "regressed" ? move.operator.replace(/\(.*/, "") : null;
  });
  expect(operators).toEqual(steps.map((step) => step.operator));
}

test("trace/a node carries what the planner reported about it", () => {
  const { search } = planGoal("firewood(?t)");
  expect(search.nodes[1]).toMatchObject({
    id: 1,
    parent: 0,
    move: { kind: "regressed", operator: "Split(?t2)", condition: { text: "firewood(?t)" } },
    cost: 2,
    estimate: 2,
    planLength: 1,
    expanded: 2,
    chosen: [{ condition: { text: "log(?t2)" }, created: 1, rejections: [] }],
  });
  expect(search.nodes[1].open.map((fact) => fact.text)).toEqual(["log(?t2)", "hasAxe"]);
  expect(search.nodes[6].move).toMatchObject({ kind: "resolved", fact: { text: "tree(oak1)" } });
  expect(search.nodes[7].expanded).toBeNull();
});

test("trace/variable names do not depend on what was planned before", () => {
  const first = planGoal("fed").search;
  planGoal("cabinRepaired");
  expect(planGoal("fed").search).toEqual(first);
});

test("trace/a goal's own variable keeps its name, even one that looks renamed", () => {
  const { search } = planGoal("firewood(?t2), log(?t)");
  expect(search.nodes[0].open.map((fact) => fact.text)).toEqual(["firewood(?t2)", "log(?t)"]);
  const others = search.nodes[1].open.map((fact) => fact.text).join();
  expect(others).toContain("?t3");
});

test("trace/constants that print alike stay apart", () => {
  const world = 'size("42").\noperator Grow needs size("42") adds size(42).';
  const { search } = planGoal("size(42)", world);
  const texts = search.nodes.flatMap((node) => node.open.map((fact) => fact.text));
  expect(texts).toEqual(["size(42)", 'size("42")']);
});

test("trace/a satisfied goal records nothing", () => {
  expect(planGoal("tree(?t)").search).toEqual({
    nodes: [],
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
  const options = planner.PlannerOptions.create({ observer: recorder.observe });
  if (!options.ok) throw new Error("bad options");
  planner.plan(world.document.state, world.document.schemas, goal.goal, options.value);
  const whole = recorder.trace();
  const few = recorder.trace(whole.solutionPath.length + 1);
  expect(few.nodes).toHaveLength(whole.solutionPath.length + 1);
  expect(few.created).toBe(whole.nodes.length);
  expect(few.expanded).toBe(whole.expanded);
  expect(few.solutionPath).toEqual(whole.solutionPath);
  expectParentsPresent(few);
  const ids = few.nodes.map((node) => node.id);
  for (const id of few.solutionPath) expect(ids).toContain(id);
  // Even a limit below the path's own length keeps the path.
  expect(recorder.trace(1).nodes.map((node) => node.id)).toEqual(whole.solutionPath);
});

test("trace/a solution with an open value is marked as passed over", () => {
  const world = "hasMap.\noperator Explore(?to) needs hasMap adds visited(?to).";
  const { search } = failGoal("visited(?somewhere)", world);
  expect(search.nodes.map((node) => node.solution)).toContainEqual({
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
  const { nodes } = result.search;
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
