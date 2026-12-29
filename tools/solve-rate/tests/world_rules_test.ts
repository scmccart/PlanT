/**
 * What a world must keep (design decisions 2 and 3): each rejection names its rule, and the
 * fixture's `check` names the world that broke it. A broken rule is a value, never an exception.
 */

import assert from "node:assert/strict";
import { test } from "node:test";
import { checkFixture } from "../src/fixture.ts";
import { describe, type Violation, type WorldFault } from "../src/violation.ts";
import { MAX_OPERATOR_COST, World } from "../src/world.ts";
import { type Layout, readmeListing, snapshotOf, typeFolder } from "./support.ts";

/** A text with one pool goal, so that only the rule under test is broken. */
const POOL = "anchor ?- anchor.";

/** The faults of a world that must be rejected. */
function faultsOf(text: string): readonly WorldFault[] {
  const loaded = World.load(text);
  if (loaded.ok) assert.fail("the world was accepted");
  return loaded.error;
}

/** A fixture with one type, `bad-type`, and in it the one world `w.plain` with no reference. */
function oneWorld(text: string): Layout {
  return {
    top: { "README.md": readmeListing(["bad-type"]) },
    types: { "bad-type": { "w.plain.plant": text } },
  };
}

/** The violations `check` finds in a fixture whose only world is `text`. */
function violationsOf(text: string, limit?: number): readonly Violation[] {
  return checkFixture(snapshotOf(oneWorld(text)), limit).violations;
}

const WORLD = { type: "bad-type", problem: "w", model: "plain" };

/** Asserts `check` finds exactly one violation, in the world `bad-type/w.plain`, and shows it. */
function assertOneViolation(text: string, expected: WorldFault, ruleText: string): void {
  const violations = violationsOf(text);
  assert.deepEqual(violations, [{ ...expected, world: WORLD }]);
  const line = describe(violations[0]);
  assert.ok(line.startsWith("bad-type/w.plain: "), line);
  assert.ok(line.includes(ruleText), line);
}

test("a world that does not load is one fault with the language's error and its position", () => {
  // The text ends inside the fact's argument list, on line 1 at column 8.
  const faults = faultsOf("at(home");
  assert.equal(faults.length, 1);
  assert.equal(faults[0].rule, "worldDoesNotLoad");
  assert.ok(faults[0].rule === "worldDoesNotLoad" && /at 1:8\b/.test(faults[0].errors[0]));

  const violations = violationsOf("at(home");
  assert.equal(violations.length, 1);
  assert.equal(violations[0].rule, "worldDoesNotLoad");
  assert.ok(describe(violations[0]).startsWith("bad-type/w.plain: the world does not load: "));
});

test("a world file that is not UTF-8 text does not load", () => {
  const snapshot = snapshotOf(oneWorld(POOL));
  const broken = {
    ...snapshot,
    folders: [
      {
        ...snapshot.folders[0],
        files: [{ name: "w.plain.plant", bytes: Uint8Array.of(0xff, 0xfe, 0x41) }],
      },
    ],
  };
  const violations = checkFixture(broken).violations;
  assert.equal(violations.length, 1);
  assert.equal(violations[0].rule, "worldDoesNotLoad");
});

test("an operator whose parameter only an effect could bind does not load: the language says so first", () => {
  // Vanish(?x) only drops: the language rejects an unbindable parameter before rule 1 is reached.
  const faults = faultsOf(`thing(a).\noperator Vanish(?x) drops thing(?x).\n${POOL}`);
  assert.equal(faults.length, 1);
  assert.equal(faults[0].rule, "worldDoesNotLoad");
});

test("pool rule 3: a world with no goal is rejected", () => {
  assert.deepEqual(faultsOf("p."), [{ rule: "noGoal" }]);
  assertOneViolation("p.", { rule: "noGoal" }, "pool rule 3");
});

test("pool rule 3: a world whose single goal has no name is rejected", () => {
  // The language allows `?- p.`; the pool cannot name it.
  assert.deepEqual(faultsOf("p.\n?- p."), [{ rule: "unnamedGoal" }]);
  assertOneViolation("p.\n?- p.", { rule: "unnamedGoal" }, "pool rule 3");
});

test("pool rule 1: a pool goal with two conditions is rejected, naming the goal", () => {
  const fault: WorldFault = { rule: "poolGoalNotOneCondition", goal: "both", conditions: 2 };
  assert.deepEqual(faultsOf("p.\nboth ?- p, q."), [fault]);
  assertOneViolation("p.\nboth ?- p, q.", fault, "pool rule 1");
});

test("pool rule 1: a pool goal with no condition is rejected too", () => {
  const fault: WorldFault = { rule: "poolGoalNotOneCondition", goal: "none", conditions: 0 };
  assert.deepEqual(faultsOf("p.\nnone ?- ."), [fault]);
});

test("pool rule 2: a variable in two pool goals is rejected, naming the variable and both goals", () => {
  const fault: WorldFault = {
    rule: "variableInTwoPoolGoals",
    variable: "?x",
    goals: ["a", "b"],
  };
  assert.deepEqual(faultsOf("p(a).\na ?- p(?x).\nb ?- q(?x)."), [fault]);
  assertOneViolation("p(a).\na ?- p(?x).\nb ?- q(?x).", fault, "pool rule 2");
});

test("pool rule 2: a variable twice in one pool goal is fine, and so are different names in two", () => {
  assert.ok(World.load("p(a, a).\nsame ?- p(?x, ?x).").ok);
  assert.ok(World.load("p(a).\na ?- p(?x).\nb ?- q(?y).").ok);
  // Constants in common are not variables.
  assert.ok(World.load("p(a).\na ?- p(a).\nb ?- q(a).").ok);
});

test("world rule 1: an operator parameter in no precondition is rejected, naming both", () => {
  // Conjure(?x) adds made(?x) and needs nothing: ADR-0005's unbound parameter.
  const fault: WorldFault = {
    rule: "parameterNotInPrecondition",
    operator: "Conjure",
    parameter: "?x",
  };
  const text = `operator Conjure(?x) adds made(?x).\n${POOL}`;
  assert.deepEqual(faultsOf(text), [fault]);
  assertOneViolation(text, fault, "world rule 1");
});

test("world rule 1: only the parameter in no precondition is named", () => {
  // Make(?x, ?y) needs have(?x) only, so ?y is the one to name.
  const text = `have(a).\noperator Make(?x, ?y) needs have(?x) adds made(?x, ?y).\n${POOL}`;
  assert.deepEqual(faultsOf(text), [
    { rule: "parameterNotInPrecondition", operator: "Make", parameter: "?y" },
  ]);
});

test("world rule 1: a parameter in a later precondition is enough", () => {
  assert.ok(World.load(`a(1).\nb(1).\noperator Go(?x) needs a(1), b(?x) adds c(?x).\n${POOL}`).ok);
});

test("world rule 2: a cost that is not a whole number is rejected, naming the operator and the cost", () => {
  const fault: WorldFault = { rule: "costNotWholeNumber", operator: "A", cost: "2.5" };
  const text = `p.\noperator A cost 2.5 needs p adds q.\n${POOL}`;
  assert.deepEqual(faultsOf(text), [fault]);
  assertOneViolation(text, fault, "world rule 2");
});

test("world rule 2: a cost of zero is a whole number", () => {
  assert.ok(World.load(`p.\noperator A cost 0 needs p adds q.\n${POOL}`).ok);
});

test("world rule 2: a cost over the limit is rejected and the limit itself is not", () => {
  // The limit is floor(9,007,199,254,740,991 / 100,001) = 90,071,091,836: the largest whole
  // number a double holds exactly, over one more than the state limit.
  assert.equal(MAX_OPERATOR_COST, 90_071_091_836);
  const atLimit = `p.\noperator A cost 90071091836 needs p adds q.\n${POOL}`;
  assert.ok(World.load(atLimit).ok);

  const over = `p.\noperator A cost 90071091837 needs p adds q.\n${POOL}`;
  const faults = faultsOf(over);
  assert.equal(faults.length, 1);
  assert.equal(faults[0].rule, "costNotWholeNumber");
  assert.ok(faults[0].rule === "costNotWholeNumber" && faults[0].operator === "A");
  assert.ok(faults[0].rule === "costNotWholeNumber" && faults[0].cost.includes("90071091837"));
  const violations = violationsOf(over);
  assert.equal(violations.length, 1);
  assert.ok(
    describe(violations[0]).startsWith("bad-type/w.plain: operator A has cost 90071091837"),
  );
  assert.ok(describe(violations[0]).includes("world rule 2"));
});

test("world rule 3: more reachable states than the limit is rejected, naming the limit", () => {
  // Wheels of five positions: three wheels have 125 states, so a limit of 124 refuses it.
  const wheel = [
    "next(a0, a1).",
    "next(a1, a2).",
    "next(a2, a3).",
    "next(a3, a4).",
    "pos(w0, a0).",
    "pos(w1, a0).",
    "pos(w2, a0).",
    "operator Step(?w, ?a, ?b) needs pos(?w, ?a), next(?a, ?b) adds pos(?w, ?b) drops pos(?w, ?a).",
    "done ?- pos(w0, a4).",
  ].join("\n");
  // At the limit the world is sound; only its reference, which this fixture has not got, is missing.
  assert.deepEqual(
    violationsOf(wheel, 125).map((violation) => violation.rule),
    ["missingReference"],
  );

  const violations = violationsOf(wheel, 124);
  assert.deepEqual(violations, [{ rule: "tooManyReachableStates", limit: 124, world: WORLD }]);
  const line = describe(violations[0]);
  assert.ok(
    line.startsWith("bad-type/w.plain: the world has more than 124 reachable states"),
    line,
  );
  assert.ok(line.includes("world rule 3"), line);
});

test("world rule 3: the real limit is 100,000, found without a limit being passed", () => {
  // Five wheels of five positions (3,125 states) and six switches that go off to on (2 each,
  // 64): 3,125 x 64 = 200,000 states, more than 100,000. The search stops at the 100,001st.
  const lines = [
    "next(a0, a1).",
    "next(a1, a2).",
    "next(a2, a3).",
    "next(a3, a4).",
    "flip(off, on).",
  ];
  for (let wheel = 0; wheel < 5; wheel++) lines.push(`pos(w${wheel}, a0).`);
  for (let toggle = 0; toggle < 6; toggle++) lines.push(`set(t${toggle}, off).`);
  lines.push(
    "operator Step(?w, ?a, ?b) cost 2 needs pos(?w, ?a), next(?a, ?b) adds pos(?w, ?b) drops pos(?w, ?a).",
    "operator Flip(?t, ?a, ?b) cost 3 needs set(?t, ?a), flip(?a, ?b) adds set(?t, ?b) drops set(?t, ?a).",
    "done ?- pos(w0, a4).",
  );
  assert.deepEqual(violationsOf(lines.join("\n")), [
    { rule: "tooManyReachableStates", limit: 100_000, world: WORLD },
  ]);
});

/** A hand that takes cups and plates: nothing stops it from taking both. */
const TAKING = [
  "on(cup, table).",
  "on(plate, table).",
  "operator Take(?item, ?place) needs on(?item, ?place) adds holding(?item) drops on(?item, ?place).",
  "held ?- holding(cup).",
];

test("world rule 4: a limit a reachable state breaks is rejected, naming the limit and the state", () => {
  // One Take leads to one held item, which keeps the limit; the second leads to two.
  assertOneViolation(
    ["limit 1 holding(?item).", ...TAKING].join("\n"),
    {
      rule: "limitBrokenInState",
      limit: "limit 1 holding(?item)",
      facts: ["holding(cup)", "holding(plate)"],
      state: ["holding(cup)", "holding(plate)"],
    },
    "world rule 4",
  );
});

test("world rule 4: a limit the start facts break is rejected", () => {
  assertOneViolation(
    ["limit 1 per ?place on(?item, ?place).", ...TAKING].join("\n"),
    {
      rule: "limitBrokenInState",
      limit: "limit 1 per ?place on(?item, ?place)",
      facts: ["on(cup, table)", "on(plate, table)"],
      state: ["on(cup, table)", "on(plate, table)"],
    },
    "world rule 4",
  );
});

test("world rule 4: a broken limit that is not the first is the one named", () => {
  const text = ["limit 2 holding(?item).", "limit 1 holding(?item).", ...TAKING].join("\n");
  const faults = violationsOf(text).map((fault) =>
    fault.rule === "limitBrokenInState" ? fault.limit : fault.rule,
  );
  assert.deepEqual(faults, ["limit 1 holding(?item)"]);
});

test("world rule 4: a true limit is accepted", () => {
  const accepted = [
    // Two items exist, so two can be held.
    "limit 2 holding(?item).",
    // Each item is on the table or in the hand, counted apart from the other item.
    "limit 1 per ?item on(?item, ?place), holding(?item).",
    // One fact that two patterns match counts once, so holding(cup) is one fact here.
    "limit 1 holding(cup), holding(cup).",
  ];
  for (const limit of accepted) {
    assert.deepEqual(
      violationsOf([limit, ...TAKING].join("\n")).map((violation) => violation.rule),
      ["missingReference"],
      limit,
    );
  }
});

test("a world that breaks several rules reports each, the pool rules first", () => {
  // An unnamed goal (pool rule 3), then a parameter in no precondition (world rule 1), then a
  // fractional cost (world rule 2).
  const text = [
    "p.",
    "operator Conjure(?x) adds made(?x).",
    "operator Slow cost 0.5 needs p adds q.",
    "?- p.",
  ].join("\n");
  assert.deepEqual(
    faultsOf(text).map((fault) => fault.rule),
    ["unnamedGoal", "parameterNotInPrecondition", "costNotWholeNumber"],
  );
});

test("a world that keeps every rule is accepted", () => {
  assert.ok(World.load(`p.\n${POOL}`).ok);
});

test("adversarial text is a failure value and never a thrown exception", () => {
  const texts = [
    "",
    "\n\n",
    "% only a comment",
    "operator",
    "operator X",
    "x ?-",
    "x ?- .",
    "?-",
    "p(",
    "p(?x).",
    'p("unterminated).',
    "\u0000",
    "\ufeffp.\nanchor ?- p.",
    "a ?- p(?x).\nb ?- p(?x).\nc ?- p(?x).",
    "operator A(?x, ?x) needs p(?x) adds q.\nanchor ?- q.",
    `operator A cost 1e400 needs p adds q.\n${POOL}`,
    `operator A cost -3 needs p adds q.\n${POOL}`,
    `operator A cost 9999999999999999999999 needs p adds q.\n${POOL}`,
    "x ".repeat(20_000),
  ];
  for (const text of texts) {
    assert.doesNotThrow(() => World.load(text), JSON.stringify(text.slice(0, 40)));
    assert.doesNotThrow(() => violationsOf(text), JSON.stringify(text.slice(0, 40)));
  }
});

test("an operator with a cost the language rejects does not load, and never reaches the oracle", () => {
  // A negative cost would let the search run backwards in cost; the language refuses it first.
  for (const cost of ["-3", "-0.5"]) {
    const loaded = World.load(`p.\noperator A cost ${cost} needs p adds q.\n${POOL}`);
    assert.ok(!loaded.ok, cost);
  }
});

test("a world's type, problem, and model come from its folder and its file name", () => {
  // tt/a-b.c-d.plant is the world 'a-b.c-d' of the type 'tt': problem a-b, model c-d.
  const snapshot = {
    files: [{ name: "README.md", bytes: new TextEncoder().encode(readmeListing(["tt"])) }],
    folders: [typeFolder("tt", { "a-b.c-d.plant": "p." })],
  };
  const violations = checkFixture(snapshot).violations;
  const noGoal = violations.find((violation) => violation.rule === "noGoal");
  assert.deepEqual(noGoal, {
    rule: "noGoal",
    world: { type: "tt", problem: "a-b", model: "c-d" },
  });
  assert.ok(describe(noGoal as Violation).startsWith("tt/a-b.c-d: "));
});
