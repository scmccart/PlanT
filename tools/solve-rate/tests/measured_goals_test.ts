/**
 * The measured goals of a world (design decision 5): every combination of one to three pool
 * conditions, by size and then by pool position, compared position by position.
 */

import assert from "node:assert/strict";
import { test } from "node:test";
import { combinations } from "../src/world.ts";
import {
  ERRANDS_FOLDED,
  ERRANDS_PLAIN,
  LAMP_PLAIN,
  LUMBER,
  loadWorld,
  poolConditions,
} from "./support.ts";

test("one to three of a pool of three: by size, then by pool position", () => {
  // Size 1: 0 1 2. Size 2, position by position: 0 1, 0 2, 1 2. Size 3: 0 1 2.
  assert.deepEqual(combinations(3), [[0], [1], [2], [0, 1], [0, 2], [1, 2], [0, 1, 2]]);
});

test("a pool of four gives 14 goals: 4 of one, 6 of two, 4 of three", () => {
  assert.deepEqual(combinations(4), [
    [0],
    [1],
    [2],
    [3],
    // Pairs, the first position held while the second runs on: 0 with 1, 2, 3; 1 with 2, 3; 2 with 3.
    [0, 1],
    [0, 2],
    [0, 3],
    [1, 2],
    [1, 3],
    [2, 3],
    // Triples, the same way: 0 1 with 2, 3; 0 2 3; 1 2 3.
    [0, 1, 2],
    [0, 1, 3],
    [0, 2, 3],
    [1, 2, 3],
  ]);
});

test("no goal combines more than three, so a pool of five gives 25 goals", () => {
  // C(5,1) + C(5,2) + C(5,3) = 5 + 10 + 10.
  const goals = combinations(5);
  assert.equal(goals.length, 25);
  assert.ok(goals.every((goal) => goal.length >= 1 && goal.length <= 3));
  assert.deepEqual(
    goals.map((goal) => goal.length),
    [...Array(5).fill(1), ...Array(10).fill(2), ...Array(10).fill(3)],
  );
  // The first and last triples: 0 1 2, and 2 3 4.
  assert.deepEqual(goals[15], [0, 1, 2]);
  assert.deepEqual(goals[24], [2, 3, 4]);
});

test("a pool of fewer than three gives only the combinations it has", () => {
  assert.deepEqual(combinations(0), []);
  assert.deepEqual(combinations(1), [[0]]);
  assert.deepEqual(combinations(2), [[0], [1], [0, 1]]);
});

test("a world's measured goals are named in pool order, and in the order the file writes the pool", () => {
  // Errands writes its pool as shop, home, fed.
  const plain = loadWorld(ERRANDS_PLAIN).measuredGoals();
  assert.deepEqual(
    plain.map((goal) => goal.names),
    [
      ["shop"],
      ["home"],
      ["fed"],
      ["shop", "home"],
      ["shop", "fed"],
      ["home", "fed"],
      ["shop", "home", "fed"],
    ],
  );

  // The folded model writes the same goals as fed, shop, home, so the same names come in that
  // order and not in the plain model's, and not in alphabetical order (fed, home, shop).
  const folded = loadWorld(ERRANDS_FOLDED).measuredGoals();
  assert.deepEqual(
    folded.map((goal) => goal.names),
    [
      ["fed"],
      ["shop"],
      ["home"],
      ["fed", "shop"],
      ["fed", "home"],
      ["shop", "home"],
      ["fed", "shop", "home"],
    ],
  );
});

test("each measured goal carries the conditions of its pool goals, in the same order", () => {
  const world = loadWorld(ERRANDS_PLAIN);
  for (const goal of world.measuredGoals()) {
    assert.deepEqual(goal.conditions.map(String), poolConditions(world, goal.names).map(String));
  }
  // The pool is shop = at(shop), home = at(home), fed = bread.
  const triple = world.measuredGoals().at(-1);
  assert.deepEqual(triple?.conditions.map(String), ["at(shop)", "at(home)", "bread"]);
});

test("the measured goals of a world of five pool goals are 25, and of two are 3", () => {
  // Lumber's pool: armed, anyLog, oakLog, warm, pine.
  assert.equal(loadWorld(LUMBER).measuredGoals().length, 25);
  // Lamp's pool: lit, dark.
  assert.deepEqual(
    loadWorld(LAMP_PLAIN)
      .measuredGoals()
      .map((goal) => goal.names),
    [["lit"], ["dark"], ["lit", "dark"]],
  );
});
