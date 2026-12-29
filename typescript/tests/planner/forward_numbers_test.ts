// Forward progression with comparisons and sums (planner design "Numbers" and "Models That
// Compute"), and a comparison with an exhaustive search on generated worlds.

import { test } from "node:test";
import assert from "node:assert/strict";
import { State } from "../../src/fact_store/mod.ts";
import type { Estimate } from "../../src/planner/forward/estimate.ts";
import { planForward } from "../../src/planner/forward/search.ts";
import { type Comparison, comparisonHoldsUnder, Expression } from "../../src/planner/numbers.ts";
import {
  ActionCost,
  ComputedFact,
  Cost,
  type Effect,
  Goal,
  OperatorSchema,
  plan,
  PlannerOptions,
  type PlannerOptionsInit,
  type PlanningFailure,
  type PlanningOutcome,
  PlanningStrategy,
  SchemaSet,
  StepArguments,
} from "../../src/planner/mod.ts";
import {
  type Constant,
  type Fact,
  GroundFact,
  isConstant,
  type Substitution,
  type Term,
} from "../../src/unification/mod.ts";
import { keyOf } from "../../src/unification/term.ts";
import { parseCondition, parseEffect, parseFact } from "../corpus/terms.ts";
import { unwrap, v } from "../helpers.ts";

// --- the notation: "hp(?e,?h-3) ammo(?a) ?a>=1", with no space inside an item ---

const items = (text: string): string[] => text.split(" ").filter((part) => part !== "");

const plain = (text: string): Fact[] => items(text).map((item) => unwrap(parseFact(item)));

/** The facts, and the comparisons. */
function conditions(text: string): { facts: Fact[]; comparisons: Comparison[] } {
  const read = items(text).map((item) => unwrap(parseCondition(item)));
  return {
    facts: read.filter((item): item is Fact => "functor" in item),
    comparisons: read.filter((item): item is Comparison => "relation" in item),
  };
}

const cost = (value: number): Cost => unwrap(Cost.create(value));

type Price = number | ((args: StepArguments) => number);

/** An operator from its head, "Shoot ?e", and its three lists. */
function op(
  head: string,
  needs: string,
  adds: string,
  deletes: string,
  price: Price,
): OperatorSchema {
  const [name, ...parameters] = items(head);
  const { facts, comparisons } = conditions(needs);
  return unwrap(
    OperatorSchema.create({
      name,
      parameters: parameters.map((p) => v(p.slice(1))),
      preconditions: facts,
      comparisons,
      addList: items(adds).map((item) => unwrap(parseEffect(item))),
      deleteList: plain(deletes),
      cost:
        typeof price === "number"
          ? ActionCost.static(cost(price))
          : ActionCost.computed((args) => cost(price(args))),
    }),
  );
}

interface World {
  readonly start: State;
  readonly schemas: SchemaSet;
  readonly goal: Goal;
}

function ground(source: Fact): GroundFact {
  const made = source.toGround();
  assert.ok(made !== undefined, `${source} is not ground`);
  return made;
}

function world(start: string, operators: OperatorSchema[], goal: string): World {
  const read = conditions(goal);
  return {
    start: State.fromFacts(plain(start).map(ground)),
    schemas: unwrap(SchemaSet.create(operators)),
    goal: unwrap(Goal.withComparisons(read.facts, read.comparisons)),
  };
}

const options = (init: PlannerOptionsInit): PlannerOptions => unwrap(PlannerOptions.create(init));

const forward = (init: PlannerOptionsInit = {}): PlannerOptions =>
  options({ strategy: PlanningStrategy.forward, ...init });

const forwardFast = (init: PlannerOptionsInit = {}): PlannerOptions =>
  options({ strategy: PlanningStrategy.forwardFast, ...init });

const BOTH = [forward(), forwardFast()];

const run = (w: World, o: PlannerOptions): PlanningOutcome => plan(w.start, w.schemas, w.goal, o);

function tuned(
  w: World,
  o: PlannerOptions,
  estimate: Estimate,
  detectAlike: boolean,
  cutOff = 1_000,
): PlanningOutcome {
  const tuning = { detectAlike, cutOff };
  return planForward(w.start, w.schemas, w.goal, o, estimate, o.clock(), tuning);
}

function steps(outcome: PlanningOutcome): string[] {
  assert.ok(outcome.kind === "success", `expected a plan`);
  return outcome.plan.steps.map((step) =>
    [step.schemaName, ...step.arguments.map(String)].join(" "),
  );
}

function totalCost(outcome: PlanningOutcome): number {
  assert.ok(outcome.kind === "success", "expected a plan");
  return outcome.plan.totalCost.value;
}

function failure(outcome: PlanningOutcome): PlanningFailure {
  assert.ok(outcome.kind === "failure", "expected a failure");
  return outcome;
}

/** Nodes expanded, then nodes created. */
const counts = (outcome: PlanningOutcome): [number, number] => [
  outcome.diagnostics.nodesExpanded,
  outcome.diagnostics.nodesCreated,
];

const collect = (): OperatorSchema => op("Collect", "coins(?n)", "coins(?n+1)", "coins(?n)", 1);

const shoot = (): OperatorSchema =>
  op("Shoot ?e", "hp(?e,?h) ammo(?a) ?a>=1", "hp(?e,?h-3) ammo(?a-1)", "hp(?e,?h) ammo(?a)", 1);

function assertExhausted(w: World): void {
  for (const o of BOTH) assert.equal(failure(run(w, o)).failureKind, "searchExhausted");
}

// --- models that compute ---

test("forward/numbers: a counter without a limit is counted up", () => {
  const w = world("coins(0)", [collect()], "coins(?n) ?n>=3");
  for (const o of BOTH) {
    const outcome = run(w, o);
    assert.deepEqual(steps(outcome), ["Collect", "Collect", "Collect"]);
    assert.deepEqual(counts(outcome), [3, 4]);
    assert.equal(outcome.diagnostics.groundSteps, 3);
  }
});

test("forward/numbers: the step limit can end the search", () => {
  const w = world("coins(0)", [collect()], "coins(?n) ?n>=100");
  const tripped = run(w, forward({ maxGroundSteps: 50 }));
  assert.equal(failure(tripped).failureKind, "groundStepLimitReached");
  assert.equal(tripped.diagnostics.groundSteps, 50);
  assert.deepEqual(counts(tripped), [0, 1]);

  const reached = run(w, forward({ maxGroundSteps: 100 }));
  assert.equal(steps(reached).length, 100);
  assert.equal(reached.diagnostics.groundSteps, 100);
});

test("forward/numbers: a step that needs nothing is made when no fact holds", () => {
  const make = op("Make", "", "c(0)", "", 1);
  const raise = op("Inc", "c(?n) ?n<5", "c(?n+1)", "c(?n)", 1);
  const w = world("", [make, raise], "c(?n) ?n>=2");
  for (const o of BOTH) assert.deepEqual(steps(run(w, o)), ["Make", "Inc", "Inc"]);
});

test("forward/numbers: a goal with a false comparison of numbers ends before setup", () => {
  const walk = op("Walk", "coins(?n)", "walked", "", 1);
  for (const operator of [collect(), walk]) {
    for (const goal of ["1>2", "coins(?n) ?n>=3 1>2"]) {
      const w = world("coins(0)", [operator], goal);
      for (const o of BOTH) {
        const outcome = run(w, o);
        assert.equal(failure(outcome).failureKind, "searchExhausted");
        assert.deepEqual(counts(outcome), [0, 0]);
        assert.equal(outcome.diagnostics.groundSteps, 0);
      }
    }
  }
  const w = world("coins(0)", [collect()], "coins(?n) ?n>=1 2>1");
  assert.deepEqual(steps(run(w, forward())), ["Collect"]);
});

test("forward/numbers: a goal that nothing can change is exhausted at once", () => {
  const w = world("hpMe(10) coins(0)", [collect()], "hpMe(?h) ?h<5");
  assertExhausted(w);
  const outcome = run(w, forward());
  assert.deepEqual(counts(outcome), [0, 1]);
  assert.equal(outcome.diagnostics.groundSteps, 0);
});

test("forward/numbers: a bounded counter exhausts an impossible goal", () => {
  const up = op("Up", "c(?n) ?n<5", "c(?n+1)", "c(?n)", 1);
  const down = op("Down", "c(?n) ?n>0", "c(?n-1)", "c(?n)", 1);
  assertExhausted(world("c(2)", [up, down], "c(?n) ?n>5"));
});

test("forward/numbers: a goal further than the estimate looks is reached at least cost", () => {
  const bundle = op("Bundle", "coins(?n)", "coins(?n+100)", "coins(?n)", 99);
  const w = world("coins(0)", [collect(), bundle], "coins(?n) ?n>=30");
  for (const cutOff of [1, 5, 20]) {
    assert.equal(totalCost(tuned(w, forward(), "max", true, cutOff)), 30);
  }

  const far = world("coins(0)", [collect()], "coins(?n) ?n>=1100");
  assert.equal(steps(run(far, forward())).length, 1_100);
});

test("forward/numbers: damage and ammunition are counted together", () => {
  const w = world("hp(goblin,7) hp(troll,3) ammo(4)", [shoot()], "hp(goblin,?h) ?h<=0");
  const outcome = run(w, forward());
  assert.deepEqual(steps(outcome), ["Shoot goblin", "Shoot goblin", "Shoot goblin"]);
  assert.ok(outcome.kind === "success");
  assert.equal(outcome.plan.validate(w.start).kind, "valid");
  const trace = unwrap(outcome.plan.simulate(w.start));
  for (const last of plain("hp(goblin,-2) hp(troll,3) ammo(1)")) {
    assert.ok(trace.finalState.contains(ground(last)), String(last));
  }

  assertExhausted(world("hp(goblin,7) ammo(2)", [shoot()], "hp(goblin,?h) ?h<=0"));
});

test("forward/numbers: a goal needs one binding for its facts and comparisons", () => {
  const w = world(
    "hp(crate,0) hp(goblin,3) enemy(goblin) ammo(1)",
    [shoot()],
    "hp(?e,?h) ?h<=0 enemy(?e)",
  );
  assert.deepEqual(steps(run(w, forward())), ["Shoot goblin"]);
});

test("forward/numbers: a step whose sum gives no number does not exist", () => {
  const add = op("Add", "count(?n)", "count(?n+1)", "count(?n)", 1);
  const w = world("count(9223372036854775806)", [add], "count(?n) ?n<0");
  assertExhausted(w);
  // Only the step to the largest integer.
  assert.equal(run(w, forward()).diagnostics.groundSteps, 1);

  const statue = world("hp(statue,none) ammo(9)", [shoot()], "hp(statue,?h) ?h<=0");
  assertExhausted(statue);
  assert.equal(run(statue, forward()).diagnostics.groundSteps, 0);
});

test("forward/numbers: an integer and a double make different facts", () => {
  const chip = op("Chip", "hp(?h)", "hp(?h-1.0)", "hp(?h)", 1);
  assert.deepEqual(steps(run(world("hp(4)", [chip], "hp(3.0)"), forward())), ["Chip"]);
  const outcome = run(world("hp(4)", [chip], "hp(3)"), forward({ maxIterations: 20 }));
  assert.equal(failure(outcome).failureKind, "iterationLimitReached");
});

test("forward/numbers: adding nothing keeps the fact", () => {
  const touch = op("Touch", "ammo(?a)", "ammo(?a-0) touched", "ammo(?a)", 1);
  const w = world("ammo(3)", [touch], "touched ammo(3)");
  assert.deepEqual(steps(run(w, forward())), ["Touch"]);
});

test("forward/numbers: an unbound parameter is refused in a model that computes", () => {
  const send = op("Send ?to", "coins(?n)", "coins(?n+1) sent(?to)", "", 1);
  const outcome = run(world("coins(0)", [send], "sent(a)"), forward());
  assert.equal(failure(outcome).refusal?.operator, "Send");
});

test("forward/numbers: cancellation ends a search without an end", () => {
  const w = world("coins(0)", [collect()], "coins(?n) ?n<0");
  const outcome = run(w, forward({ signal: AbortSignal.abort() }));
  assert.equal(failure(outcome).failureKind, "cancelled");
});

// --- models that only compare ---

test("forward/numbers: a model that only compares lists its steps first", () => {
  const fill = (): OperatorSchema => op("Fill ?s", "slot(?s) ?s>=4", "filled(?s)", "", 1);
  const start = "slot(1) slot(2) slot(3) slot(4) slot(5)";
  const solved = run(world(start, [fill()], "filled(?s) ?s>4"), forward());
  assert.deepEqual(steps(solved), ["Fill 5"]);
  // A step that a comparison rules out does not count.
  assert.equal(solved.diagnostics.groundSteps, 2);

  const limited = run(world(start, [fill()], "filled(5)"), forward({ maxGroundSteps: 1 }));
  assert.equal(failure(limited).failureKind, "groundStepLimitReached");
  assert.deepEqual(counts(limited), [0, 0]);

  // No reached fact meets the goal, so no node is created.
  const unmet = run(world(start, [fill()], "filled(?s) ?s<4"), forward());
  assert.equal(failure(unmet).failureKind, "searchExhausted");
  assert.deepEqual(counts(unmet), [0, 0]);
});

// --- interchangeable objects ---

test("forward/numbers: numbers are not interchangeable once something compares", () => {
  // Each slot can be freed and squeezed into; only one of them is large enough to enter.
  const free = op("Free ?s", "slot(?s) full(?s)", "open(?s)", "full(?s)", 1);
  const enter = op("Enter", "open(?s) ?s>=4", "inside", "", 1);
  const squeeze = op("Squeeze", "open(?s)", "inside", "", 9);
  const w = world("slot(3) slot(5) full(3) full(5)", [free, enter, squeeze], "inside");
  assert.deepEqual(steps(run(w, forward())), ["Free 5", "Enter"]);
});

test("forward/numbers: a step deletes a fact not met when the step was made", () => {
  const raise = op("Raise", "c(?n) ?n<3", "c(?n+1)", "c(?n) flag", 1);
  const mark = op("Mark", "c(0)", "flag", "", 1);
  assertExhausted(world("c(0)", [raise, mark], "c(2) flag"));
});

const many = (functor: string, count: number): string =>
  Array.from({ length: count }, (_, i) => `${functor}(${functor[0]}${i})`).join(" ");

function payForTrees(byName: boolean): World {
  const price = byName
    ? (args: StepArguments): number => {
        const tree = args.at(0);
        assert.ok(tree.kind === "known");
        return String(tree.value) === "t9" ? 1 : 2;
      }
    : 1;
  const fell = op("Fell ?t", "tree(?t) wood(?w)", "wood(?w+1)", "tree(?t) wood(?w)", price);
  return world(`${many("tree", 10)} wood(0)`, [fell], "wood(?w) ?w>=2");
}

test("forward/numbers: a cost function with a parameter turns groups off when computing", () => {
  const grouped = payForTrees(false);
  const without = tuned(grouped, forward(), "max", false);
  assert.ok(counts(run(grouped, forward()))[1] < counts(without)[1]);

  const priced = payForTrees(true);
  const outcome = run(priced, forward());
  assert.equal(totalCost(outcome), 3);
  assert.deepEqual(counts(outcome), counts(tuned(priced, forward(), "max", false)));
});

// --- generated worlds against an exhaustive search ---

const keyOfState = (state: State): string =>
  [...state.facts()]
    .map((found) => `${found.functor}(${found.args.map((a) => keyOf(a)).join(",")})`)
    .sort()
    .join(" ");

function valueUnder(term: Term, bindings: Substitution): Constant {
  const value = isConstant(term) ? term : bindings.walk(term);
  assert.ok(isConstant(value), `${term} has no value`);
  return value;
}

/** The fact that the effect adds, or `undefined` when a sum gives no number. */
function groundEffect(effect: Effect, bindings: Substitution): GroundFact | undefined {
  const args: Constant[] = [];
  const written = effect instanceof ComputedFact ? effect.args : (effect.args as Term[]);
  for (const arg of written) {
    if (arg instanceof Expression) {
      const number = arg.evaluate((variable) => valueUnder(variable, bindings));
      if (number === undefined) return undefined;
      args.push(number);
    } else {
      args.push(valueUnder(arg, bindings));
    }
  }
  return unwrap(GroundFact.create(effect.functor, args));
}

function allMoves(w: World, from: State): Array<[State, number]> {
  const moves: Array<[State, number]> = [];
  for (const schema of w.schemas.schemas) {
    for (const bindings of Goal.of(schema.preconditions).satisfy(from)) {
      if (!schema.comparisons.every((c) => comparisonHoldsUnder(c, bindings))) continue;
      const adds = schema.addList.map((effect) => groundEffect(effect, bindings));
      if (adds.includes(undefined)) continue;
      const deletes = schema.deleteList.map((found) =>
        unwrap(
          GroundFact.create(
            found.functor,
            found.args.map((term) => valueUnder(term, bindings)),
          ),
        ),
      );
      const to = from.apply(deletes, adds as GroundFact[]);
      const price =
        schema.cost.kind === "static"
          ? schema.cost.cost
          : schema.cost.evaluate(
              StepArguments.of(schema.parameters.map((p) => [p, valueUnder(p, bindings)] as const)),
              w.start,
            );
      moves.push([to, price.value]);
    }
  }
  return moves;
}

/** The least cost of a plan, by applying every step to every state, layer by layer. */
function exhaustive(w: World, maxLength: number | undefined): number | "unreachable" | "tooLarge" {
  let costs = new Map<string, [State, number]>([[keyOfState(w.start), [w.start, 0]]]);
  const moves = new Map<string, Array<[State, number]>>();
  for (let length = 0; length !== maxLength; length++) {
    const next = new Map(costs);
    let changed = false;
    for (const [key, [from, reached]] of costs) {
      let known = moves.get(key);
      if (known === undefined) {
        known = allMoves(w, from);
        moves.set(key, known);
      }
      for (const [to, price] of known) {
        const toKey = keyOfState(to);
        const total = reached + price;
        const best = next.get(toKey);
        if (best === undefined || total < best[1]) {
          next.set(toKey, [to, total]);
          changed = true;
        }
      }
    }
    if (next.size > 400) return "tooLarge";
    costs = next;
    if (!changed) break;
  }
  let least: number | "unreachable" = "unreachable";
  for (const [found, total] of costs.values()) {
    if (w.goal.isSatisfiedBy(found) === undefined) continue;
    if (least === "unreachable" || total < least) least = total;
  }
  return least;
}

// Mulberry32, so that a seed gives the same world in every run.
class Random {
  #state: number;

  constructor(seed: number) {
    this.#state = seed >>> 0;
  }

  below(limit: number): number {
    this.#state = (this.#state + 0x6d2b79f5) >>> 0;
    let x = this.#state;
    x = Math.imul(x ^ (x >>> 15), x | 1);
    x ^= x + Math.imul(x ^ (x >>> 7), x | 61);
    return ((x ^ (x >>> 14)) >>> 0) % limit;
  }

  percent(chance: number): boolean {
    return this.below(100) < chance;
  }

  pick<T>(from: ReadonlyArray<T>): T {
    return from[this.below(from.length)];
  }
}

const bytes = (args: StepArguments): number => {
  let total = 0;
  for (let i = 0; i < args.length; i++) {
    const argument = args.at(i);
    assert.ok(argument.kind === "known");
    for (const byte of new TextEncoder().encode(String(argument.value))) total += byte;
  }
  return total % 4;
};

/**
 * A small world in which constant limits hold every number that changes, so its states are finite.
 * `m0` and `m1` hold the same facts in most worlds, and nothing names them.
 */
function randomNumbers(seed: number): World {
  const random = new Random(seed);
  const double = random.percent(15);
  const step = (n: number): string => `${n}${double ? ".5" : ""}`;
  const start = [`c(${random.below(4)})`, `d(${random.below(3)})`, `hp(m0,${1 + random.below(3)})`];
  start.push(start[2].replace("m0", "m1"));
  if (random.percent(30)) start.push(`hp(m1,${random.below(4)})`);
  if (random.percent(40)) start.push("on");
  if (random.percent(10)) start.push("c(none)");

  const operators: OperatorSchema[] = [];
  const operatorCount = 2 + random.below(3);
  for (let number = 0; number < operatorCount; number++) {
    const needs: string[] = [];
    const adds: string[] = [];
    const deletes: string[] = [];
    let head = `Op${number}`;
    for (const [item, variable] of [
      ["c(?a)", "?a"],
      ["d(?b)", "?b"],
      ["hp(?m,?h)", "?h"],
    ]) {
      if (!random.percent(45)) continue;
      needs.push(item);
      if (random.percent(70)) {
        const by = step(random.below(3));
        // Limits in the direction it moves.
        const up = random.percent(50);
        const limit = up ? `${variable}<${1 + random.below(5)}` : `${variable}>${random.below(3)}`;
        adds.push(item.replace(variable, `${variable}${up ? "+" : "-"}${by}`));
        needs.push(limit);
      }
      if (random.percent(80)) deletes.push(item);
      if (variable === "?h" && random.percent(50)) {
        head += " ?m";
        if (random.percent(50)) adds.push("tag(?m)");
      }
    }
    if (needs.includes("c(?a)") && needs.includes("d(?b)")) {
      if (random.percent(40)) {
        needs.push("?a+?b<=5", "?a+?b>=-5");
        adds.push("d(?a+?b)");
      }
      if (random.percent(30)) needs.push("?a>=?b");
    }
    if (random.percent(30)) needs.push("on");
    const flag = random.below(10);
    if (flag <= 2) adds.push("on");
    else if (flag <= 4) deletes.push("on");
    if (random.percent(10)) adds.push("d(1)");
    const price = random.pick([0, 1, 1, 2, 3]);
    operators.push(
      op(
        head,
        needs.join(" "),
        adds.join(" "),
        deletes.join(" "),
        random.percent(10) ? bytes : price,
      ),
    );
  }
  return world(start.join(" "), operators, randomGoal(random));
}

function randomGoal(random: Random): string {
  const goal: string[] = [];
  for (const [item, variable] of [
    ["c(?x)", "?x"],
    ["d(?y)", "?y"],
    ["hp(?z,?g)", "?g"],
  ]) {
    if (!random.percent(45)) continue;
    const relation = random.pick(["<", "<=", ">", ">="]);
    goal.push(item, `${variable}${relation}${random.below(6)}`);
  }
  if (goal.length === 0 || random.percent(25)) goal.push(random.pick(["on", "tag(?z)", "tag(m1)"]));
  if (goal.includes("c(?x)") && goal.includes("d(?y)")) {
    goal.push(random.pick(["?x>?y", "?x+?y>=6", "?x<=?y-1"]));
  }
  return goal.join(" ");
}

test("forward/numbers: generated worlds agree with an exhaustive search", () => {
  let solved = 0;
  let impossible = 0;
  let computing = 0;
  let cut = 0;
  for (let seed = 0; seed < 4_000; seed++) {
    const w = randomNumbers(seed);
    if (w.goal.isSatisfiedBy(w.start) !== undefined) continue;
    const maxPlanLength = [undefined, undefined, 2, 4][seed % 4];
    const least = exhaustive(w, maxPlanLength);
    if (least === "tooLarge") continue;
    if (w.schemas.schemas.some((s) => s.addList.some((e) => e instanceof ComputedFact))) {
      computing++;
    }
    for (const [make, estimate] of [
      [forward, "max"],
      [forwardFast, "sum"],
    ] as const) {
      const o = make(maxPlanLength === undefined ? {} : { maxPlanLength });
      const full = run(w, o);
      const outcomes = [tuned(w, o, estimate, false)];
      for (const cutOff of [1, 5, 50]) outcomes.push(tuned(w, o, estimate, true, cutOff));
      if (String(counts(outcomes[1])) !== String(counts(full))) cut++;
      outcomes.push(full);
      for (const found of outcomes) {
        const label: string = `world ${seed}, ${estimate}, least ${least}`;
        if (found.kind === "success" && least !== "unreachable") {
          assert.equal(found.plan.validate(w.start).kind, "valid", label);
          assert.ok(maxPlanLength === undefined || found.plan.steps.length <= maxPlanLength, label);
          if (estimate === "max") assert.equal(found.plan.totalCost.value, least, label);
          solved++;
        } else {
          assert.ok(found.kind === "failure" && least === "unreachable", label);
          assert.equal(found.failureKind, "searchExhausted", label);
          impossible++;
        }
      }
    }
  }
  // The generator still makes worlds that try each rule.
  assert.ok(solved > 1_000, `${solved} solved`);
  assert.ok(impossible > 1_000, `${impossible} impossible`);
  assert.ok(computing > 1_000, `${computing} that compute`);
  assert.ok(cut > 100, `${cut} where the cut-off mattered`);
});

test("forward/numbers: the order of the start facts changes nothing", () => {
  for (let seed = 0; seed < 1_000; seed++) {
    const w = randomNumbers(seed);
    const first = run(w, forward());
    const reversed = { ...w, start: State.fromFacts([...w.start.facts()].reverse()) };
    const second = run(reversed, forward());
    const label = `world ${seed}`;
    assert.deepEqual(counts(first), counts(second), label);
    assert.equal(first.diagnostics.groundSteps, second.diagnostics.groundSteps, label);
    assert.equal(first.kind, second.kind, label);
    if (first.kind === "success") assert.deepEqual(steps(first), steps(second), label);
  }
});
