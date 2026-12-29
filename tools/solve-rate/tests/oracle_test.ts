/**
 * The oracle on worlds small enough to work out by hand (design decision 4). Every expected
 * figure has its working in a comment, and none is read from the tool's own output.
 */

import assert from "node:assert/strict";
import { test } from "node:test";
import { type Judgement, judge } from "../src/oracle.ts";
import { MAX_REACHABLE_STATES } from "../src/world.ts";
import {
  conditionsOf,
  ERRANDS_FOLDED,
  ERRANDS_PLAIN,
  ERRANDS_STOCKED,
  LUMBER,
  loadWorld,
  NAPS_PLAIN,
  WHEELS,
} from "./support.ts";

/** A small world: `lines`, then one pool goal, because a world needs one and these tests ask their own. */
function small(...lines: readonly string[]): string {
  return [...lines, "anchor ?- anchor."].join("\n");
}

/** Judges `goals`, each written as the conditions of one goal, over the world `text`. */
function judged(text: string, goals: readonly string[], limit?: number): Judgement {
  const result = judge(loadWorld(text), goals.map(conditionsOf), limit);
  if (!result.ok) assert.fail(`the oracle refused the world: ${JSON.stringify(result.error)}`);
  return result.value;
}

test("a solvable goal gets its least cost, and every answer kind is told apart", () => {
  // Errands: at(home) 0, at(park) 1, at(shop) 3 (Walk, Stroll), shop + bread 7 (3 + Buy 4).
  const { answers } = judged(ERRANDS_PLAIN, [
    "at(shop)", // solvable, 3
    "at(home)", // holds at the start
    "bread", // solvable, 7
    "at(shop), bread", // solvable, 7: the last state
    "at(home), bread", // no state has both: leaving home is the only way to reach bread
    "at(mars)", // a fact no state has
  ]);
  assert.deepEqual(answers, [
    { answer: "solvable", leastCost: 3 },
    { answer: "holdsAtStart" },
    { answer: "solvable", leastCost: 7 },
    { answer: "solvable", leastCost: 7 },
    { answer: "impossible" },
    { answer: "impossible" },
  ]);
});

test("a goal that holds at the start needs no step, even when it is a conjunction", () => {
  // Stocked errands start with at(home) and bread, so both together hold with no step.
  const { answers } = judged(ERRANDS_STOCKED, ["at(home), bread", "bread", "at(shop)"]);
  assert.deepEqual(answers, [
    { answer: "holdsAtStart" },
    { answer: "holdsAtStart" },
    // Taxi 10 or Walk, Stroll 3: the cheaper is 3.
    { answer: "solvable", leastCost: 3 },
  ]);
});

test("answers come back in the order the goals were given", () => {
  const forward = judged(ERRANDS_PLAIN, ["bread", "at(home)", "at(shop)"]).answers;
  const backward = judged(ERRANDS_PLAIN, ["at(shop)", "at(home)", "bread"]).answers;
  assert.deepEqual(forward, [
    { answer: "solvable", leastCost: 7 },
    { answer: "holdsAtStart" },
    { answer: "solvable", leastCost: 3 },
  ]);
  assert.deepEqual(backward, [...forward].reverse());
});

test("a goal with a variable holds when some binding makes it a fact of a state", () => {
  // Lumber: each of two trees is standing, a log, or burnt, and only moves forward. Oak costs 3
  // to make a log (Chop) and 2 more to burn it. Elm costs 1 to make a log (Saw) and 2 to burn it.
  // fire holds when a tree is burnt. A state costs the sum of its trees' costs.
  const { answers } = judged(LUMBER, [
    "tree(?t)", // oak and elm are standing at the start
    "log(?a)", // elm first: Saw, 1
    "log(?x), tree(?x)", // a tree is never both a log and standing: impossible
    "log(?x), tree(?y)", // elm a log (1), oak still standing: 1
    "log(?x), fire", // oak log 3 + elm burnt 3 = 6, or elm log 1 + oak burnt 5 = 6
    "log(pine)", // there is no pine
  ]);
  assert.deepEqual(answers, [
    { answer: "holdsAtStart" },
    { answer: "solvable", leastCost: 1 },
    { answer: "impossible" },
    { answer: "solvable", leastCost: 1 },
    { answer: "solvable", leastCost: 6 },
    { answer: "impossible" },
  ]);
});

test("a variable two conditions share is bound once", () => {
  // Wheels: three wheels step a0 -> a4 (2 a step) or Jump a0 -> a3 (5). With ?w shared, one wheel
  // must be at a4 and at a3 at once, which no wheel is. Unshared, w0 reaches a4 (7) while w1
  // reaches a3 (5), the least cost being 7 + 5 = 12.
  const { answers } = judged(WHEELS, ["pos(?w, a4), pos(?w, a3)", "pos(?v, a4), pos(?w, a3)"]);
  assert.deepEqual(answers, [{ answer: "impossible" }, { answer: "solvable", leastCost: 12 }]);
});

test("a state found first by a dear path is given its cheaper cost when a cheaper path comes later", () => {
  // Errands writes Taxi first, so the shop is first reached at 10, then found again at
  // Walk 1 + Stroll 2 = 3. Bread follows the shop: 3 + Buy 4 = 7, not 10 + 4 = 14.
  const { answers } = judged(ERRANDS_PLAIN, ["at(shop)", "bread"]);
  assert.deepEqual(answers, [
    { answer: "solvable", leastCost: 3 },
    { answer: "solvable", leastCost: 7 },
  ]);

  // Lumber writes Chop (3) before Saw (1), so the elm's log is first reached at 3, then at 1.
  assert.deepEqual(judged(LUMBER, ["log(elm)"]).answers, [{ answer: "solvable", leastCost: 1 }]);
});

test("the least costs do not depend on the order the operators are written in", () => {
  // The same errands with the operators written in the opposite order: the cheap way to the shop
  // (3) is now found before the dear one (10), and every answer is the same.
  const reversed = [
    "at(home).",
    "operator Buy cost 4 needs at(shop) adds bread.",
    "operator Stroll cost 2 needs at(park) adds at(shop) drops at(park).",
    "operator Walk needs at(home) adds at(park) drops at(home).",
    "operator Taxi cost 10 needs at(home) adds at(shop) drops at(home).",
    "shop ?- at(shop).",
  ].join("\n");
  const goals = ["at(shop)", "bread", "at(park)", "at(shop), bread"];
  const same = judged(ERRANDS_PLAIN, goals);
  const other = judged(reversed, goals);
  assert.deepEqual(other, same);
  assert.deepEqual(other.answers, [
    { answer: "solvable", leastCost: 3 },
    { answer: "solvable", leastCost: 7 },
    { answer: "solvable", leastCost: 1 },
    { answer: "solvable", leastCost: 7 },
  ]);
});

test("a goal reached only by steps of cost zero is solvable at a least cost of 0", () => {
  // Naps: Wake and Stand both cost 0. standing does not hold at the start and is reached at 0, so
  // it is solvable and not 'holds at the start'. asleep holds at the start; no state has both.
  const { answers } = judged(NAPS_PLAIN, ["standing", "asleep", "standing, asleep", "awake"]);
  assert.deepEqual(answers, [
    { answer: "solvable", leastCost: 0 },
    { answer: "holdsAtStart" },
    { answer: "impossible" },
    { answer: "solvable", leastCost: 0 },
  ]);
});

test("a step that costs nothing does not make a dear path look cheap", () => {
  // Free then dear: the goal needs Wake (0) and Pay (6), so 6; the one dear step is not skipped.
  const text = small(
    "asleep.",
    "operator Wake cost 0 needs asleep adds awake drops asleep.",
    "operator Pay cost 6 needs awake adds paid.",
  );
  assert.deepEqual(judged(text, ["paid"]).answers, [{ answer: "solvable", leastCost: 6 }]);
});

test("the reachable states are counted once each, however they are reached", () => {
  const states = (...text: string[]): number => judged(small(...text), ["p"]).reachableStates;

  assert.equal(judged(ERRANDS_PLAIN, ["at(shop)"]).reachableStates, 4); // home, park, shop, shop + bread
  assert.equal(judged(ERRANDS_FOLDED, ["at(shop)"]).reachableStates, 3); // home, shop, shop + bread
  assert.equal(judged(NAPS_PLAIN, ["standing"]).reachableStates, 3); // asleep, awake, awake + standing
  assert.equal(judged(LUMBER, ["fire"]).reachableStates, 9); // 3 stages of oak x 3 of elm
  assert.equal(judged(WHEELS, ["pos(w0, a4)"]).reachableStates, 125); // 5 positions ^ 3 wheels

  // No operator: the start state alone.
  assert.equal(states("p."), 1);
  // A step that changes nothing (adds what is there) reaches no new state.
  assert.equal(states("p.", "operator Noop needs p adds p."), 1);
  // A fact no operator touches is in every state and does not split any.
  assert.equal(states("p.", "fixed(1).", "fixed(2).", "operator Make needs p adds q."), 2);
  // A diamond: {s}, {s,a}, {s,b}, and {s,a,b} reached two ways (A then B, B then A) is one state.
  assert.equal(
    states(
      "s.",
      "operator A needs s adds a.",
      "operator B needs s adds b.",
      "operator C needs a adds b.",
      "operator D needs b adds a.",
    ),
    4,
  );
});

test("a step is (state minus deletes) plus adds, so a fact added and dropped is added", () => {
  // Flip drops q and adds q from {p}: the state is {p} minus {q}, plus {q} = {p, q}. Two states,
  // and q is reached in one step of the default cost, 1.
  const flip = small("p.", "operator Flip needs p adds q drops q.");
  const { answers, reachableStates } = judged(flip, ["q"]);
  assert.equal(reachableStates, 2);
  assert.deepEqual(answers, [{ answer: "solvable", leastCost: 1 }]);
});

test('the string "1" and the integer 1 are different facts', () => {
  // Swap turns have(1) into have("1"): two states. A key that treated them as one fact would
  // find one state and no way to reach have("1").
  const text = small("have(1).", 'operator Swap needs have(1) adds have("1") drops have(1).');
  const { answers, reachableStates } = judged(text, ['have("1")', "have(1)"]);
  assert.equal(reachableStates, 2);
  assert.deepEqual(answers, [{ answer: "solvable", leastCost: 1 }, { answer: "holdsAtStart" }]);
});

test("a world with exactly the limit of reachable states is judged, and one more is refused", () => {
  // Wheels has 125 states: a limit of 125 allows all of them, a limit of 124 stops at the 125th.
  const world = loadWorld(WHEELS);
  const goals = [conditionsOf("pos(w0, a4)")];

  const allowed = judge(world, goals, 125);
  assert.ok(allowed.ok);
  assert.equal(allowed.value.reachableStates, 125);

  const refused = judge(world, goals, 124);
  assert.deepEqual(refused, { ok: false, error: { rule: "tooManyReachableStates", limit: 124 } });
});

test("the limit is world rule 3's 100,000 and a caller cannot raise it", () => {
  assert.equal(MAX_REACHABLE_STATES, 100_000);
  // A limit above the rule is capped at the rule, so a world of 125 states is judged the same.
  const result = judge(loadWorld(WHEELS), [conditionsOf("pos(w0, a4)")], 10_000_000);
  assert.ok(result.ok);
  assert.equal(result.value.reachableStates, 125);
});

test("a limit answers no goal: the same world with and without a true one is judged the same", () => {
  const goals = ["at(shop)", "at(shop), at(home)", "at(shop), bread", "at(home)"];
  // The errand runner is in one place, so `at(shop), at(home)` is impossible either way.
  assert.deepEqual(
    judged(`limit 1 at(?place).\n${ERRANDS_PLAIN}`, goals),
    judged(ERRANDS_PLAIN, goals),
  );
});

test("a goal is judged the same alone as beside other goals", () => {
  const goals = ["at(shop)", "bread", "at(home)", "at(shop), at(home)"];
  const together = judged(ERRANDS_PLAIN, goals).answers;
  goals.forEach((goal, position) => {
    assert.deepEqual(judged(ERRANDS_PLAIN, [goal]).answers, [together[position]], goal);
  });
});

test("wheels: the least cost of a goal is the sum over wheels, taking the cheaper way for each", () => {
  // One wheel: a1 2, a2 4, a3 5 (Jump, not 6), a4 7 (Jump then a step, not 8).
  // The wheels do not interact, so a goal on several wheels costs the sum of the wheels' costs.
  const { answers } = judged(WHEELS, [
    "pos(w0, a4)", // 7
    "pos(w1, a3)", // 5
    "pos(w2, a2)", // 4
    "pos(?w, a4)", // any one wheel at a4: 7
    "pos(w0, a4), pos(w1, a3), pos(w2, a2)", // 7 + 5 + 4 = 16
    "pos(w0, a4), pos(?w, a4)", // w0 itself is at a4, 7
  ]);
  assert.deepEqual(answers, [
    { answer: "solvable", leastCost: 7 },
    { answer: "solvable", leastCost: 5 },
    { answer: "solvable", leastCost: 4 },
    { answer: "solvable", leastCost: 7 },
    { answer: "solvable", leastCost: 16 },
    { answer: "solvable", leastCost: 7 },
  ]);
});
