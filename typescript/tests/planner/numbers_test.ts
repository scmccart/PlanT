// Comparisons and sums in the model (`docs/designs/planner.md`, "Numbers"; ADR-0021): the
// arithmetic, which goals hold, which schemas and goals are accepted, what a plan says about
// numbers, and which strategies turn such a model down.

import { test } from "node:test";
import assert from "node:assert/strict";
import fc from "fast-check";
import { State } from "../../src/fact_store/mod.ts";
import {
  Comparison,
  Cost,
  Effect,
  Expression,
  Goal,
  type NumberConstant,
  type Operand,
  OperatorSchema,
  Plan,
  PlanningStrategy,
  type PlanningStrategyName,
  PlanStep,
  plan,
  PlannerOptions,
  type PlanningFailure,
  type Relation,
  SchemaSet,
  type SchemaValidationErrorKind,
} from "../../src/planner/mod.ts";
import { Constant, type Fact, type GroundFact, type Term } from "../../src/unification/mod.ts";
import { c, unwrap, v, fact as termFact } from "../helpers.ts";

// --- builders --------------------------------------------------------------------------------

// `?name` is a variable, an integer is itself, and anything else is a string.
function term(text: string): Term {
  if (text.startsWith("?")) return v(text.slice(1));
  return /^-?\d+$/.test(text) ? Constant.long(BigInt(text)) : c(text);
}

const fact = (functor: string, ...args: string[]): Fact => termFact(functor, ...args.map(term));

function ground(functor: string, ...args: string[]): GroundFact {
  const held = fact(functor, ...args).toGround();
  assert.ok(held !== undefined);
  return held;
}

const double = (value: number): NumberConstant => unwrap(Constant.double(value));
const long = (value: bigint): NumberConstant => Constant.long(value);
const of = (operand: Operand | bigint): Expression => Expression.of(operand);
const compareVariable = (name: string, relation: Relation, n: bigint): Comparison =>
  Comparison.of(of(v(name)), relation, of(n));

const nothingBound = (): undefined => undefined;
const holds = (left: Operand | bigint, relation: Relation, right: Operand | bigint): boolean =>
  Comparison.of(of(left), relation, of(right)).holds(nothingBound);
const sum = (
  first: Operand | bigint,
  sign: "+" | "-",
  second: Operand | bigint,
): NumberConstant | undefined => of(first).append(sign, second).evaluate(nothingBound);

function assertNumber(
  actual: NumberConstant | undefined,
  expected: NumberConstant | undefined,
): void {
  const shown = (n: NumberConstant | undefined): unknown => n && [n.kind, n.value];
  assert.deepEqual(shown(actual), shown(expected));
}

const MAX = 2n ** 63n - 1n;
const MIN = -(2n ** 63n);

// --- the arithmetic --------------------------------------------------------------------------

test("numbers/a sum is read from left to right", () => {
  const read = of(v("a")).minus(2n).minus(1n);

  assertNumber(
    read.evaluate(() => long(10n)),
    long(7n),
  );
});

test("numbers/a double on either side gives a double", () => {
  assertNumber(sum(4n, "-", double(1)), double(3));
  assertNumber(sum(double(1), "+", 4n), double(5));
  assertNumber(sum(4n, "-", 1n), long(3n));
});

test("numbers/an integer is converted to the nearest double, ties to even", () => {
  // 2^53 + 1 lies halfway between two doubles, and 2^53 + 3 likewise.
  const halfway = (offset: bigint): NumberConstant | undefined =>
    sum(9_007_199_254_740_992n + offset, "+", double(0));

  assertNumber(halfway(1n), double(9_007_199_254_740_992));
  assertNumber(halfway(3n), double(9_007_199_254_740_996));
});

test("numbers/a result outside its range gives nothing", () => {
  assert.equal(sum(MAX, "+", 1n), undefined);
  assert.equal(sum(MIN, "-", 1n), undefined);
  assert.equal(sum(double(Number.MAX_VALUE), "+", double(Number.MAX_VALUE)), undefined);
  assertNumber(sum(MAX, "+", 0n), long(MAX));
  assertNumber(sum(MIN, "-", 0n), long(MIN));
});

test("numbers/a later operand does not bring an overflow back", () => {
  assert.equal(of(MAX).plus(1n).minus(1n).evaluate(nothingBound), undefined);
});

test("numbers/a result of negative zero is zero", () => {
  const zero = sum(double(-0), "-", double(0));

  assert.ok(Object.is(zero?.value, 0));
});

test("numbers/an operand that is not a number gives nothing", () => {
  const health = of(v("h"));

  for (const constant of [c("none"), Constant.bool(true)]) {
    assert.equal(
      health.evaluate(() => constant),
      undefined,
    );
    for (const relation of ["<=", ">="] as const) {
      const comparison = Comparison.of(health, relation, health);
      assert.equal(
        comparison.holds(() => constant),
        false,
      );
    }
  }
  assert.equal(health.evaluate(nothingBound), undefined);
});

test("numbers/each relation holds where it should", () => {
  const table: ReadonlyArray<[Relation, boolean[]]> = [
    ["<", [true, false, false]],
    ["<=", [true, true, false]],
    [">", [false, false, true]],
    [">=", [false, true, true]],
  ];
  for (const [relation, expected] of table) {
    assert.deepEqual(
      [1n, 2n, 3n].map((left) => holds(left, relation, 2n)),
      expected,
      relation,
    );
  }
});

test("numbers/an integer and a double are compared by exact value", () => {
  assert.ok(holds(4n, "<=", double(4)));
  assert.ok(holds(4n, ">=", double(4)));
  assert.ok(holds(9_007_199_254_740_993n, ">", double(9_007_199_254_740_992)));
  assert.ok(holds(double(-1.5), "<", -1n));
  assert.ok(holds(-2n, "<", double(-1.5)));
  // 2^63 is one more than the largest integer, which converts to it.
  assert.ok(holds(MAX, "<", double(2 ** 63)));
  assert.ok(holds(MIN, ">=", double(-(2 ** 63))));
  assert.ok(holds(MIN, ">", double(-1e300)));
});

test("numbers/expressions are equal only when written alike", () => {
  const health = of(v("h"));

  assert.ok(health.minus(3n).equals(of(v("h")).minus(3n)));
  assert.ok(!health.minus(2n).minus(1n).equals(health.minus(3n)));
  assert.ok(!health.plus(-3n).equals(health.minus(3n)));
  assert.ok(!health.minus(3n).equals(health.minus(double(3))));
  assert.ok(!health.equals(of(v("i"))));
});

test("numbers/an effect without a sum is a fact", () => {
  const effect = unwrap(Effect.create("hp", [of(v("e")), of(3n)]));

  assert.ok(Effect.equals(effect, fact("hp", "?e", "3")));
  assert.equal(effect.constructor.name, "Fact");
  assert.ok(!Effect.create(" ", []).ok);
  assert.ok(!Effect.create(" ", [of(1n).plus(1n)]).ok);
});

test("numbers/they display as the language writes them", () => {
  const effect = unwrap(Effect.create("hp", [v("e"), of(v("h")).minus(-5n)]));

  assert.equal(String(effect), "hp(?e, ?h - -5)");
  assert.equal(String(compareVariable("h", "<=", 0n)), "?h <= 0");
});

// --- goals -----------------------------------------------------------------------------------

function goalOf(conditions: Fact[], comparisons: Comparison[]): Goal {
  return unwrap(Goal.withComparisons(conditions, comparisons));
}

const dead = (who: string): Goal =>
  goalOf([fact("hp", who, "?h")], [compareVariable("h", "<=", 0n)]);

test("numbers/a goal with a threshold holds at and past it", () => {
  for (const [health, satisfied] of [
    ["-2", true],
    ["0", true],
    ["1", false],
    ["none", false],
  ] as const) {
    const state = State.fromFacts([ground("hp", "goblin", health)]);
    assert.equal(dead("goblin").isSatisfiedBy(state) !== undefined, satisfied, health);
  }
});

test("numbers/one binding has to meet the facts and the comparisons", () => {
  const goal = goalOf(
    [fact("hp", "?e", "?h"), fact("enemy", "?e")],
    [compareVariable("h", "<=", 0n)],
  );
  const state = (goblin: string): State =>
    State.fromFacts([
      ground("hp", "crate", "0"),
      ground("hp", "goblin", goblin),
      ground("enemy", "goblin"),
    ]);

  assert.equal(goal.isSatisfiedBy(state("5")), undefined);
  assert.ok(goal.isSatisfiedBy(state("0")) !== undefined);
});

test("numbers/a goal that compares a variable of no condition is rejected", () => {
  const built = Goal.withComparisons(
    [fact("ammo", "?a")],
    [compareVariable("a", ">=", 1n), compareVariable("amo", ">=", 1n)],
  );

  assert.ok(!built.ok);
  assert.equal(built.error.kind, "unboundNumericVariable");
  assert.ok(built.error.variable.equals(v("amo")));
  assert.match(String(built.error), /\?amo/);
});

test("numbers/goals that differ in a comparison are not equal", () => {
  assert.ok(dead("goblin").equals(dead("goblin")));
  assert.ok(!dead("goblin").equals(Goal.of([fact("hp", "goblin", "?h")])));
  assert.ok(
    !dead("goblin").equals(goalOf([fact("hp", "goblin", "?h")], [compareVariable("h", "<", 0n)])),
  );
});

// --- registration ----------------------------------------------------------------------------

function findings(schema: OperatorSchema): Array<[SchemaValidationErrorKind, string]> {
  const registered = SchemaSet.create([schema]);
  assert.ok(!registered.ok);
  return registered.error.errors.map((error) => {
    assert.ok(error.message.includes(error.schemaName));
    return [error.kind, error.offendingSymbol];
  });
}

const operator = (options: Parameters<typeof OperatorSchema.create>[0]): OperatorSchema =>
  unwrap(OperatorSchema.create(options));

test("numbers/a misspelled variable in a comparison is found once", () => {
  const schema = operator({
    name: "Shoot",
    preconditions: [fact("ammo", "?a")],
    comparisons: [compareVariable("amo", ">=", 1n), compareVariable("amo", "<=", 9n)],
    addList: [fact("shot")],
  });

  assert.deepEqual(findings(schema), [["unboundNumericVariable", "?amo"]]);
});

test("numbers/a parameter alone gives a compared variable no value", () => {
  const schema = operator({
    name: "Wait",
    parameters: [v("n")],
    comparisons: [compareVariable("n", ">", 0n)],
    addList: [fact("waited")],
  });

  // Not also an unused or an unbindable parameter.
  assert.deepEqual(findings(schema), [["unboundNumericVariable", "?n"]]);
});

test("numbers/a variable of a sum needs a precondition and is reported once", () => {
  const counted = unwrap(Effect.create("count", [of(v("n")).plus(1n)]));
  const schema = operator({ name: "Count", addList: [counted, fact("last", "?n")] });

  assert.deepEqual(findings(schema), [["unboundNumericVariable", "?n"]]);
});

test("numbers/the numeric finding comes first for its schema", () => {
  const schema = operator({
    name: "Mix",
    comparisons: [compareVariable("n", ">", 0n)],
    addList: [fact("at", "?stray")],
  });

  assert.deepEqual(findings(schema), [
    ["unboundNumericVariable", "?n"],
    ["unboundEffectVariable", "?stray"],
  ]);
});

// `Shoot(?e)` takes 3 from the health of `?e`.
function shoot(comparisons: Comparison[] = []): OperatorSchema {
  const health = fact("hp", "?e", "?h");
  return operator({
    name: "Shoot",
    parameters: [v("e")],
    preconditions: [health],
    comparisons,
    addList: [unwrap(Effect.create("hp", [v("e"), of(v("h")).minus(3n)]))],
    deleteList: [health],
  });
}

test("numbers/schemas that differ in a comparison or a sum are not equal", () => {
  const more = shoot([compareVariable("h", ">", 0n)]);
  const plain = operator({
    name: "Shoot",
    parameters: [v("e")],
    preconditions: [fact("hp", "?e", "?h")],
    addList: [fact("hp", "?e", "3")],
    deleteList: [fact("hp", "?e", "?h")],
  });
  assert.ok(!shoot().equals(more));
  assert.ok(!shoot().equals(plain));
  assert.ok(!plain.equals(shoot()));
  assert.ok(shoot().equals(shoot()));
  assert.ok(SchemaSet.create([more]).ok);
});

test("numbers/standardizeApart renames comparisons and sums with the facts", () => {
  const copy = shoot([compareVariable("h", ">", 0n)]).standardizeApart();
  const health = copy.preconditions[0].args[1];

  assert.notEqual(String(health), "?h");
  assert.equal(String(copy.comparisons[0]), `${health} > 0`);
  assert.equal(String(copy.addList[0]), `hp(${copy.parameters[0]}, ${health} - 3)`);
});

// --- plans -----------------------------------------------------------------------------------

const one = unwrap(Cost.create(1));

function twoShots(goal: Goal): Plan {
  const shot = (from: string, to: string): PlanStep =>
    unwrap(
      PlanStep.create({
        schemaName: "Shoot",
        arguments: [c("goblin")],
        preconditions: [ground("hp", "goblin", from)],
        addList: [ground("hp", "goblin", to)],
        deleteList: [ground("hp", "goblin", from)],
        cost: one,
      }),
    );
  return Plan.create([shot("10", "7"), shot("7", "4")], goal, unwrap(Cost.create(2)));
}

const goblin = (health: string): State => State.fromFacts([ground("hp", "goblin", health)]);

test("numbers/a simulated plan passes through its numbers", () => {
  const trace = unwrapTrace(twoShots(Goal.of([])), goblin("10"));

  assert.equal(trace.length, 3);
  for (const [i, health] of ["10", "7", "4"].entries()) {
    assert.ok(trace[i].equals(goblin(health)));
  }
});

function unwrapTrace(steps: Plan, from: State): ReadonlyArray<State> {
  const simulated = steps.simulate(from);
  assert.ok(simulated.ok);
  return simulated.value.states;
}

test("numbers/a number that has drifted is a missing precondition", () => {
  const validity = twoShots(Goal.of([])).validate(goblin("9"));

  assert.ok(validity.kind === "preconditionsNotMet");
  assert.equal(validity.firstFailingStep, 0);
  assert.deepEqual(validity.missing.map(String), ["hp(goblin, 10)"]);
});

test("numbers/a threshold that the last state misses leaves the goal unsatisfied", () => {
  const validity = twoShots(dead("goblin")).validate(goblin("10"));

  assert.ok(validity.kind === "goalNotSatisfied");
  assert.deepEqual(validity.missing.map(String), ["hp(goblin, ?h)"]);
  const fourOrLess = goalOf([fact("hp", "goblin", "?h")], [compareVariable("h", "<=", 4n)]);
  assert.equal(twoShots(fourOrLess).validate(goblin("10")).kind, "valid");
});

test("numbers/a comparison over two conditions blames every condition", () => {
  const goal = goalOf(
    [fact("hp", "goblin", "?h"), fact("hp", "orc", "?o")],
    [Comparison.of(of(v("h")), ">", of(v("o")))],
  );
  const state = State.fromFacts([ground("hp", "goblin", "1"), ground("hp", "orc", "2")]);
  const validity = Plan.create([], goal, Cost.ZERO).validate(state);

  assert.ok(validity.kind === "goalNotSatisfied");
  assert.equal(validity.missing.length, 2);
});

// --- the closest goal set of a failure before search -----------------------------------------

test("numbers/the closest goal set holds the conditions no fact meets", () => {
  const goal = goalOf(
    [fact("hp", "goblin", "?h"), fact("at", "hill"), fact("place", "hill")],
    [compareVariable("h", "<=", 0n)],
  );
  const failure = refused([walk()], goal, PlanningStrategy.backward());

  assert.deepEqual(failure.diagnostics.closestGoalSet.map(String), ["at(hill)", "hp(goblin, ?h)"]);
});

// --- refusals --------------------------------------------------------------------------------

// `Walk(?p)`, without a number in it.
function walk(): OperatorSchema {
  return operator({
    name: "Walk",
    parameters: [v("p")],
    preconditions: [fact("place", "?p")],
    addList: [fact("at", "?p")],
  });
}

const optionsFor = (strategy: PlanningStrategy): PlannerOptions =>
  unwrap(PlannerOptions.create({ strategy }));

function refused(
  schemas: OperatorSchema[],
  goal: Goal,
  strategy: PlanningStrategy,
): PlanningFailure {
  const state = State.fromFacts([ground("hp", "goblin", "4"), ground("place", "hill")]);
  const outcome = plan(state, unwrap(SchemaSet.create(schemas)), goal, optionsFor(strategy));

  assert.ok(outcome.kind === "failure");
  assert.equal(outcome.failureKind, "strategyCannotHandleModel");
  assert.equal(outcome.diagnostics.nodesExpanded, 0);
  assert.equal(outcome.diagnostics.nodesCreated, 0);
  return outcome;
}

function assertRefusedForNumbers(strategy: PlanningStrategy, name: PlanningStrategyName): void {
  const atHill = Goal.of([fact("at", "hill")]);
  const compares = operator({
    name: "Finish",
    preconditions: [fact("hp", "?e", "?h")],
    comparisons: [compareVariable("h", "<=", 0n)],
    addList: [fact("won")],
  });

  const cases: ReadonlyArray<[OperatorSchema[], Goal, string]> = [
    [[walk(), shoot(), compares], atHill, "Shoot"],
    [[walk(), compares, shoot()], atHill, "Finish"],
    [[walk(), shoot()], dead("goblin"), "Shoot"],
  ];
  for (const [schemas, goal, named] of cases) {
    const { refusal } = refused(schemas, goal, strategy);
    assert.equal(refusal?.strategy, name);
    assert.equal(refusal?.operator, named);
    assert.deepEqual(refusal?.reason, { kind: "numbers" });
  }

  const { refusal } = refused([walk()], dead("goblin"), strategy);
  assert.ok(refusal !== undefined);
  assert.equal(refusal.operator, undefined);
  assert.equal(String(refusal), `strategy '${name}', the goal: it compares or computes numbers`);
}

test("numbers/backward refuses a model that compares or computes", () => {
  assertRefusedForNumbers(PlanningStrategy.backward(), "backward");
});

// Until these strategies can plan with numbers.
test("numbers/the forward strategies refuse such a model for now", () => {
  assertRefusedForNumbers(PlanningStrategy.forward, "forward");
  assertRefusedForNumbers(PlanningStrategy.forwardFast, "forwardFast");
});

test("numbers/an unbound parameter is refused before the numbers", () => {
  const send = operator({
    name: "Send",
    parameters: [v("to")],
    addList: [fact("at", "?to")],
  });
  const { refusal } = refused([shoot(), send], dead("goblin"), PlanningStrategy.forward);

  assert.equal(refusal?.operator, "Send");
  assert.equal(refusal?.reason.kind, "unboundParameter");
});

test("numbers/a goal that already holds is not refused", () => {
  const state = goblin("0");
  for (const strategy of [PlanningStrategy.forward, PlanningStrategy.backward()]) {
    const schemas = unwrap(SchemaSet.create([shoot()]));
    const outcome = plan(state, schemas, dead("goblin"), optionsFor(strategy));
    assert.equal(outcome.kind, "success");
  }
});

test("numbers/numbers that are only matched are not refused", () => {
  const take = operator({
    name: "Take",
    parameters: [v("n")],
    preconditions: [fact("slot", "?n")],
    addList: [fact("taken", "?n")],
  });
  const outcome = plan(
    State.fromFacts([ground("slot", "1")]),
    unwrap(SchemaSet.create([take])),
    Goal.of([fact("taken", "1")]),
    optionsFor(PlanningStrategy.backward()),
  );

  assert.ok(outcome.kind === "success");
  assert.equal(String(outcome.plan), "Take(1)");
});

// --- the arithmetic, against wider integers --------------------------------------------------

const integers: fc.Arbitrary<bigint> = fc.oneof(
  fc.bigInt({ min: -20n, max: 20n }),
  fc.bigInt({ min: MIN, max: MAX }),
  fc.bigInt({ min: 0n, max: 3n }).map((below) => MAX - below),
  fc.bigInt({ min: 0n, max: 3n }).map((above) => MIN + above),
);

test("numbers/property: an integer sum is exact or nothing", () => {
  const rest = fc.array(fc.tuple(fc.boolean(), integers), { maxLength: 4 });
  fc.assert(
    fc.property(integers, rest, (first, operands) => {
      let expression = of(first);
      let expected: bigint | undefined = first;
      for (const [plus, operand] of operands) {
        expression = expression.append(plus ? "+" : "-", operand);
        if (expected === undefined) continue;
        const total: bigint = plus ? expected + operand : expected - operand;
        expected = BigInt.asIntN(64, total) === total ? total : undefined;
      }
      assertNumber(
        expression.evaluate(nothingBound),
        expected === undefined ? undefined : long(expected),
      );
    }),
    { numRuns: 500 },
  );
});

// The double is `mantissa * 2^exponent`, which a bigint holds exactly once both sides are scaled,
// and the integer is often right beside it.
test("numbers/property: an integer and a double are compared by exact value", () => {
  const limit = 2n ** 53n;
  fc.assert(
    fc.property(
      fc.bigInt({ min: -limit, max: limit }),
      fc.integer({ min: -12, max: 12 }),
      fc.option(fc.bigInt({ min: -2n, max: 2n })),
      integers,
      (mantissa, exponent, beside, anywhere) => {
        const value = Number(mantissa) * 2 ** exponent;
        const scale = exponent < 0 ? 1n << BigInt(-exponent) : 1n;
        const scaled = exponent < 0 ? mantissa : mantissa << BigInt(exponent);
        const near = beside === null ? undefined : scaled / scale + beside;
        const integer = near !== undefined && BigInt.asIntN(64, near) === near ? near : anywhere;
        const order = integer * scale;

        const table: ReadonlyArray<[Relation, Relation, boolean]> = [
          ["<", ">", order < scaled],
          ["<=", ">=", order <= scaled],
          [">", "<", order > scaled],
          [">=", "<=", order >= scaled],
        ];
        for (const [relation, mirrored, expected] of table) {
          assert.equal(holds(integer, relation, double(value)), expected);
          assert.equal(holds(double(value), mirrored, integer), expected);
        }
      },
    ),
    { numRuns: 500 },
  );
});
