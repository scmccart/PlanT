// @vitest-environment node
import { expect, test } from "vitest";
import type { RejectionView, SearchNode } from "../../src/planner/views.ts";
import {
  describeFate,
  describeMove,
  describeNoSupplier,
  describeRejection,
  isDeadEnd,
} from "../../src/search/explain.ts";
import { WORLDS } from "../../src/worlds/lumberjack/presets.ts";
import { failGoal, OPTIONS, planGoal } from "../support/runs.ts";

function rejectionsOf(node: SearchNode): string[] {
  return node.chosen.flatMap((each) => each.rejections.map(describeRejection));
}

test("explain/a condition nothing supplies", () => {
  const [root] = failGoal("fish(jack)").search.nodes;
  expect(isDeadEnd(root)).toBe(true);
  expect(describeFate(root)).toBe("Dead end. Nothing came of this node.");
  expect(describeNoSupplier(root.chosen[0])).toBe("No fact or operator supplies fish(jack).");
});

test("explain/an operator that would remove a needed fact", () => {
  const [root] = failGoal("log(oak1), firewood(oak1)").search.nodes;
  expect(isDeadEnd(root)).toBe(true);
  expect(describeNoSupplier(root.chosen[0])).toBeNull();
  expect(rejectionsOf(root)).toEqual(["Split would remove log(oak1), which is still needed."]);
});

test("explain/a run cut by the plan-length limit, with repeats counted", () => {
  const { nodes } = failGoal("firewood(?t)", WORLDS.lumberjack.text, {
    ...OPTIONS,
    maxPlanLength: 2,
  }).search;
  const last = nodes[nodes.length - 1];
  expect(isDeadEnd(last)).toBe(true);
  expect(rejectionsOf(last)).toEqual([
    "TakeAxe would make the plan longer than the limit allows. Reported 2 times.",
  ]);
});

test("explain/a removal accepted earlier that a later value makes harmful", () => {
  const { nodes } = failGoal("firewood(oak1)", WORLDS.walking.text, {
    ...OPTIONS,
    maxIterations: 200,
  }).search;
  const texts = nodes.flatMap(rejectionsOf);
  expect(texts).toContainEqual(expect.stringMatching(/^The fact .* already in the plan removes /));
  expect(texts).toContainEqual(expect.stringMatching(/^With Walk, a step in the plan would /));
});

// docs/guide/visualizer.md explains the limit with this reason.
test("explain/the exhausting preset fails for one reason throughout", () => {
  const { nodes } = failGoal("fed, cabinRepaired, firewood(?t)").search;
  const deadEnds = nodes.filter(isDeadEnd);
  expect(deadEnds).toHaveLength(2);
  for (const node of deadEnds) {
    expect(rejectionsOf(node)).toEqual(["TakeAxe would remove axeInShed, which is still needed."]);
  }
});

test("explain/an unknown reason is shown by name", () => {
  const rejection: RejectionView = {
    candidate: { kind: "operator", name: "Chop" },
    reason: "tooWindy",
    fact: null,
    count: 1,
  };
  expect(describeRejection(rejection)).toBe("Chop was rejected. The planner's reason: tooWindy.");
});

test("explain/nodes that are not dead ends", () => {
  const { nodes } = planGoal("firewood(?t)").search;
  expect(nodes.filter(isDeadEnd)).toEqual([]);
  expect(describeFate(nodes[0])).toBe("It led to 1 node.");
  expect(describeFate(nodes[6])).toContain("the plan the planner returned");
  expect(describeFate(nodes[7])).toBe("The search ended before it got to this node.");
});

test("explain/moves name the condition and what else the step supplies", () => {
  const { nodes } = planGoal("firewood(?t)").search;
  expect(describeMove(nodes[3])).toBe(
    "TakeAxe supplies hasAxe, so it goes in front of the steps found so far. The same step also supplies hasAxe.",
  );
  expect(describeMove(nodes[6])).toContain("tree(oak1) is true at the start");
});
