// @vitest-environment node
import { expect, test } from "vitest";
import { layoutTree, NODE_HEIGHT, NODE_WIDTH, neighbour } from "../../src/search/layout.ts";
import {
  fitTree,
  isVisible,
  openingView,
  reveal,
  SMALLEST,
  zoomAt,
} from "../../src/search/viewport.ts";
import { WORLDS } from "../../src/worlds/lumberjack/presets.ts";
import { failGoal, nodesOf, OPTIONS, planGoal } from "../support/runs.ts";

const big = layoutTree(
  nodesOf(failGoal("firewood(oak1)", WORLDS.walking.text, { ...OPTIONS, maxIterations: 300 })),
);
const small = layoutTree(nodesOf(planGoal("firewood(?t)")));
const size = { width: 900, height: 500 };

test("layout/no two nodes overlap and all are inside the drawing", () => {
  const rows = new Map<number, number[]>();
  for (const { x, y } of big.placed) {
    rows.set(y, [...(rows.get(y) ?? []), x]);
    expect(x >= 0 && x + NODE_WIDTH <= big.width && y + NODE_HEIGHT <= big.height).toBe(true);
  }
  expect(big.placed.length).toBeGreaterThan(300);
  for (const row of rows.values()) {
    row.sort((a, b) => a - b);
    for (let i = 1; i < row.length; i++) expect(row[i] - row[i - 1]).toBeGreaterThan(NODE_WIDTH);
  }
});

test("layout/a branch thousands of nodes deep does not overflow the stack", () => {
  const [root] = nodesOf(planGoal("fed"));
  const chain = Array.from({ length: 20_000 }, (_, id) => ({
    ...root,
    id,
    parent: id === 0 ? null : id - 1,
  }));
  expect(layoutTree(chain).placed).toHaveLength(20_000);
});

test("layout/a later pass is laid out from its own root", () => {
  const { passes } = planGoal("fed, cabinRepaired, firewood(?t)").search;
  const layout = layoutTree(passes[1].nodes);
  expect(layout.placed[0].node.id).toBeGreaterThan(0);
  expect(layout.placed[0].y).toBe(0);
  const right = Math.max(...layout.placed.map((each) => each.x)) + NODE_WIDTH;
  expect(layout.width).toBe(right);
});

test("layout/children left out of the trace are counted", () => {
  const nodes = nodesOf(planGoal("firewood(?t)"));
  expect(small.placed.every((each) => each.omitted === 0)).toBe(true);
  expect(layoutTree(nodes.slice(0, 7)).byId.get(5)?.omitted).toBe(2);
});

test("layout/moving between nodes", () => {
  const path = new Set([0, 1, 2, 3, 5, 6]);
  const go = (id: number, direction: Parameters<typeof neighbour>[2]): number => {
    const from = small.byId.get(id);
    if (from === undefined) throw new Error(`no node ${id}`);
    return neighbour(small, from, direction, path).node.id;
  };
  expect([go(0, "parent"), go(0, "child"), go(2, "child")]).toEqual([0, 1, 3]);
  expect([go(3, "right"), go(4, "right"), go(4, "left")]).toEqual([4, 4, 3]);
  expect([go(8, "parent"), go(8, "root"), go(8, "child")]).toEqual([5, 0, 8]);
});

test("viewport/fitting shows every node, and opening shows a readable root", () => {
  const fitted = fitTree(small, size, small.placed[0]);
  for (const each of small.placed) {
    expect(reveal(fitted, each, size)).toBe(fitted);
    expect(isVisible(each, fitted, size)).toBe(true);
  }
  for (const layout of [small, big]) {
    const opened = openingView(layout, size);
    expect(opened.scale).toBe(1);
    expect(reveal(opened, layout.placed[0], size)).toBe(opened);
  }
});

test("viewport/zooming keeps the point under the pointer and stays in range", () => {
  const view = { x: 10, y: 20, scale: 1 };
  const zoomed = zoomAt(view, 1.5, 300, 200);
  expect((300 - zoomed.x) / zoomed.scale).toBeCloseTo(290);
  expect((200 - zoomed.y) / zoomed.scale).toBeCloseTo(180);
  expect(zoomAt(view, 100, 0, 0).scale).toBe(2);
  expect(zoomAt(view, 0.0001, 0, 0).scale).toBe(SMALLEST);
});

test("viewport/fitting a tree too large to see whole shows the part around the selection", () => {
  const last = big.placed[big.placed.length - 1];
  const view = fitTree(big, size, last);
  expect(view.scale).toBe(SMALLEST);
  expect(reveal(view, last, size)).toBe(view);
});

test("viewport/revealing a node out of view centres it", () => {
  const last = big.placed[big.placed.length - 1];
  const view = reveal(openingView(big, size), last, size);
  expect((last.x + NODE_WIDTH / 2) * view.scale + view.x).toBeCloseTo(size.width / 2);
  expect(isVisible(last, view, size)).toBe(true);
});
