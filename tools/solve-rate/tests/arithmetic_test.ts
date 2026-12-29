/**
 * The oracle's comparisons and sums, over worlds of one or two steps. Each expected answer is
 * worked out by hand from the rules of the `numeric-conditions` spec, and the last tests show the
 * oracle refusing a world whose numbers have no limit and a pool goal that compares.
 */

import assert from "node:assert/strict";
import { test } from "node:test";
import { type Judgement, judge } from "../src/oracle.ts";
import { World } from "../src/world.ts";
import { conditionsOf, loadWorld } from "./support.ts";

/** Judges `goals` over the world of `lines`, which gets the pool goal every world needs. */
function judged(lines: readonly string[], goals: readonly string[], limit?: number): Judgement {
  const text = [...lines, "anchor ?- anchor."].join("\n");
  const result = judge(loadWorld(text), goals.map(conditionsOf), limit);
  if (!result.ok) assert.fail(`the oracle refused the world: ${JSON.stringify(result.error)}`);
  return result.value;
}

/** Whether `comparison` over `?x` is true when `?x` is `value`. */
function isTrue(value: string, comparison: string): boolean {
  const { answers } = judged(
    [`n(${value}).`, `operator Test needs n(?x), ${comparison} adds yes.`],
    ["yes"],
  );
  return answers[0].answer === "solvable";
}

/** The facts `r(...)` of the state one step leaves, when the step adds `r(<sum>)` over `?x`. */
function gives(value: string, sum: string, expected: string): boolean {
  const { answers } = judged(
    [`n(${value}).`, `operator Make needs n(?x) adds r(${sum}).`],
    [`r(${expected})`],
  );
  return answers[0].answer === "solvable";
}

/** Whether a step that adds `r(<sum>)` over `?x` exists at all. */
function hasStep(value: string, sum: string): boolean {
  return (
    judged([`n(${value}).`, `operator Make needs n(?x) adds r(${sum}).`], ["r(?any)"]).answers[0]
      .answer === "solvable"
  );
}

test("enough ammunition: a step applies only when its comparison is true", () => {
  assert.equal(isTrue("1", "?x >= 1"), true);
  assert.equal(isTrue("0", "?x >= 1"), false);
});

test("each relation at, below, and above the threshold", () => {
  const table: readonly (readonly [string, boolean, boolean, boolean])[] = [
    ["<", true, false, false],
    ["<=", true, true, false],
    [">", false, false, true],
    [">=", false, true, true],
  ];
  for (const [relation, below, at, above] of table) {
    assert.equal(isTrue("-1", `?x ${relation} 0`), below, `-1 ${relation} 0`);
    assert.equal(isTrue("0", `?x ${relation} 0`), at, `0 ${relation} 0`);
    assert.equal(isTrue("1", `?x ${relation} 0`), above, `1 ${relation} 0`);
  }
});

test("one binding makes every fact match and every comparison true", () => {
  // The crate is at 0 and is no enemy; the goblin is an enemy and is at 5.
  const world = [
    "hp(crate, 0).",
    "hp(goblin, 5).",
    "enemy(goblin).",
    "operator Win needs hp(?e, ?h), ?h <= 0, enemy(?e) adds won.",
  ];
  assert.deepEqual(judged(world, ["won"]).answers, [{ answer: "impossible" }]);
  assert.deepEqual(judged([...world, "enemy(crate)."], ["won"]).answers, [
    { answer: "solvable", leastCost: 1 },
  ]);
});

test("damage: the sum is worked out when the step is made, and the old value is dropped", () => {
  // 10 -> 7 is one shot. The guard keeps the health above -3, so the states are 10, 7, 4, 1, -2.
  const { answers, reachableStates } = judged(
    [
      "hp(goblin, 10).",
      "operator Shoot(?e) needs hp(?e, ?h), ?h > 0 adds hp(?e, ?h - 3) drops hp(?e, ?h).",
    ],
    ["hp(goblin, 7)", "hp(goblin, -2)", "hp(goblin, 7), hp(goblin, 10)", "hp(goblin, -5)"],
  );
  assert.equal(reachableStates, 5);
  assert.deepEqual(answers, [
    { answer: "solvable", leastCost: 1 },
    { answer: "solvable", leastCost: 4 },
    { answer: "impossible" },
    { answer: "impossible" },
  ]);
});

test("a sum is read from left to right", () => {
  assert.equal(gives("10", "?x - 2 - 1", "7"), true);
  assert.equal(gives("10", "?x - 2 - 1", "9"), false);
});

test("a step that computes the value it drops keeps the fact", () => {
  // The state after the step is the state before it, so there is one state.
  const { reachableStates } = judged(
    ["ammo(2).", "operator Hold needs ammo(?a) adds ammo(?a - 0) drops ammo(?a)."],
    ["ammo(2)"],
  );
  assert.equal(reachableStates, 1);
});

test("integers stay integers, and a double on either side gives a double", () => {
  assert.equal(gives("4", "?x - 1", "3"), true);
  assert.equal(gives("4", "?x - 1", "3.0"), false);
  assert.equal(gives("4", "?x - 1.0", "3.0"), true);
  assert.equal(gives("4", "?x - 1.0", "3"), false);
  assert.equal(gives("4.0", "?x - 1", "3.0"), true);
  // 0.0 - 0 is a double zero, and so is -0.5 + 0.5.
  assert.equal(gives("-0.5", "?x + 0.5", "0.0"), true);
});

test("an integer is converted to the nearest double before it is added to one", () => {
  // 2^53 + 1 lies halfway between two doubles, and the even one is 2^53. 2^53 + 3 goes up to + 4.
  assert.equal(gives("9007199254740993", "?x + 0.0", "9007199254740992.0"), true);
  assert.equal(gives("9007199254740995", "?x + 0.0", "9007199254740996.0"), true);
});

test("a comparison is of exact values, also between an integer and a double", () => {
  assert.equal(isTrue("4", "?x >= 4.0"), true);
  assert.equal(isTrue("4", "?x <= 4.0"), true);
  assert.equal(isTrue("4", "?x > 4.0"), false);
  assert.equal(isTrue("4", "?x < 4.0"), false);
  assert.equal(isTrue("9007199254740993", "?x > 9007199254740992.0"), true);
  assert.equal(isTrue("9007199254740993", "?x <= 9007199254740992.0"), false);
  assert.equal(isTrue("-9007199254740993", "?x < -9007199254740992.0"), true);
  // A double holds 0.5 exactly, and 0.1 + 0.2 is a little more than 0.3.
  assert.equal(isTrue("0.5", "?x > 0"), true);
  assert.equal(isTrue("-0.5", "?x < 0"), true);
  assert.equal(isTrue("0.1", "?x + 0.2 > 0.3"), true);
  // The least positive double, which is subnormal.
  assert.equal(isTrue("5e-324", "?x > 0"), true);
  assert.equal(isTrue("1e308", "?x > 9223372036854775807"), true);
});

test("a sum outside 64 bits or not finite gives no step, and the search goes on", () => {
  assert.equal(hasStep("9223372036854775807", "?x + 1"), false);
  assert.equal(hasStep("9223372036854775806", "?x + 1"), true);
  assert.equal(hasStep("-9223372036854775808", "?x - 1"), false);
  // Every part of the sum must be in range, and not only its end.
  assert.equal(hasStep("9223372036854775807", "?x + 1 - 1"), false);
  assert.equal(hasStep("1.7e308", "?x + 1.7e308"), false);
  assert.equal(isTrue("9223372036854775807", "?x + 1 > 0"), false);
});

test("an operand that is not a number gives no step and no true comparison", () => {
  for (const value of ["none", '"3"', "true"]) {
    assert.equal(hasStep(value, "?x + 1"), false, value);
    assert.equal(isTrue(value, "?x > 0"), false, value);
    assert.equal(isTrue(value, "?x <= 0"), false, value);
  }
});

test("a world whose counter has no limit is refused by the rule on reachable states", () => {
  const text = "n(0).\noperator Count needs n(?x) adds n(?x + 1) drops n(?x).\nanchor ?- anchor.";
  assert.deepEqual(judge(loadWorld(text), [conditionsOf("n(5)")], 1000), {
    ok: false,
    error: { rule: "tooManyReachableStates", limit: 1000 },
  });
  // A comparison that stops the counter at 9 leaves ten states.
  const stopped = judged(
    ["n(0).", "operator Count needs n(?x), ?x < 9 adds n(?x + 1) drops n(?x)."],
    ["n(9)", "n(10)"],
  );
  assert.equal(stopped.reachableStates, 10);
  assert.deepEqual(stopped.answers, [
    { answer: "solvable", leastCost: 9 },
    { answer: "impossible" },
  ]);
});

test("a pool goal that compares is refused, because a pool goal is one fact", () => {
  assert.deepEqual(World.load("n(0).\nlow ?- n(?x), ?x < 1."), {
    ok: false,
    error: [{ rule: "poolGoalNotOneCondition", goal: "low", conditions: 1, comparisons: 1 }],
  });
});
