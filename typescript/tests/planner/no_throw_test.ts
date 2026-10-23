import assert from "node:assert/strict";
import fc from "fast-check";
import { State } from "../../src/fact_store/state.ts";
import { Cost } from "../../src/planner/cost.ts";
import { Goal } from "../../src/planner/goal.ts";
import { PlannerOptions } from "../../src/planner/options.ts";
import { plan } from "../../src/planner/planner.ts";
import { ActionCost, OperatorSchema } from "../../src/planner/schema.ts";
import { SchemaSet } from "../../src/planner/schema_set.ts";
import { Fact, GroundFact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import { Constant, type Term, Variable } from "../../src/unification/term.ts";

// The no-throw promise: no caller-constructible input drives `plan`, `Plan.simulate`, or
// `Plan.validate` into a throw. The domain is built from four fixed blueprint schemas that each
// satisfy every SchemaSet registration rule, with distinct names, so any subset registers and
// every generated case reaches `plan`. `Explore` is the ADR-0005 add-only-bindable pattern: paired
// with `visited(?somewhere)` it reaches an unground solution, exercising extraction's failure
// path. Computed host costs and cost sums near the float limit are outside this property.

function unwrap<T, E extends { toString(): string }>(r: Result<T, E>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error}`);
  return r.value;
}
const c = (s: string) => unwrap(Constant.string(s));
const v = (name: string) => unwrap(Variable.create(name));
const fact = (functor: string, ...args: Term[]) => unwrap(Fact.create(functor, args));
const gfact = (functor: string, ...args: string[]) =>
  unwrap(GroundFact.create(functor, args.map(c)));
const one = ActionCost.static(unwrap(Cost.create(1)));

function blueprint(name: string): OperatorSchema {
  const make = (spec: Parameters<typeof OperatorSchema.create>[0]) =>
    unwrap(OperatorSchema.create({ ...spec, cost: one }));
  switch (name) {
    case "GetResource":
      return make({ name, preconditions: [fact("resource")], addList: [fact("gotResource")] });
    case "NoOp":
      return make({ name, addList: [fact("gotResource")] });
    case "Transform":
      return make({
        name,
        parameters: [v("x")],
        preconditions: [fact("pred1", v("x"))],
        addList: [fact("pred2", v("x"))],
        deleteList: [fact("pred1", v("x"))],
      });
    case "Explore":
      return make({
        name,
        parameters: [v("x")],
        preconditions: [fact("gate")],
        addList: [fact("visited", v("x"))],
      });
  }
  throw new Error(`unknown blueprint ${name}`);
}

const OBJECTS = ["a", "b", "c"];
const goalShapes: ReadonlyArray<(object: string) => Fact[]> = [
  () => [fact("gotResource")],
  (o) => [fact("pred2", c(o))],
  () => [fact("pred2", v("somewhere"))],
  (o) => [fact("visited", c(o))],
  () => [fact("visited", v("somewhere"))],
  (o) => [fact("gotResource"), fact("pred2", c(o))],
];

interface Case {
  readonly schemas: ReadonlyArray<string>;
  readonly facts: ReadonlyArray<GroundFact>;
  readonly goal: ReadonlyArray<Fact>;
  readonly maxIterations: number | null;
  readonly maxPlanLength: number | undefined;
  readonly timeoutMs: number | undefined;
  readonly branch: boolean;
  readonly aborted: boolean;
}

const caseArb: fc.Arbitrary<Case> = fc.record({
  schemas: fc.subarray(["GetResource", "NoOp", "Transform", "Explore"]),
  facts: fc.tuple(
    fc.boolean(),
    fc.boolean(),
    fc.array(fc.boolean(), { minLength: 3, maxLength: 3 }),
  ).map(([resource, gate, pred1]) => [
    ...(resource ? [gfact("resource")] : []),
    ...(gate ? [gfact("gate")] : []),
    ...OBJECTS.filter((_, i) => pred1[i]).map((o) => gfact("pred1", o)),
  ]),
  goal: fc.tuple(fc.nat(goalShapes.length - 1), fc.constantFrom(...OBJECTS))
    .map(([shape, object]) => goalShapes[shape](object)),
  maxIterations: fc.oneof(fc.constant(null), fc.nat(40)),
  maxPlanLength: fc.option(fc.nat(5), { nil: undefined }),
  timeoutMs: fc.option(fc.nat(30), { nil: undefined }),
  branch: fc.boolean(),
  aborted: fc.boolean(),
});

function run(testCase: Case): "success" | "ungroundPlanStep" | "other" {
  const schemas = unwrap(SchemaSet.create(testCase.schemas.map(blueprint)));
  const state = State.fromFacts(testCase.facts);
  const goal = Goal.of(testCase.goal);
  let ticks = 0;
  const controller = new AbortController();
  if (testCase.aborted) controller.abort();
  const options = unwrap(PlannerOptions.create({
    maxIterations: testCase.maxIterations,
    maxPlanLength: testCase.maxPlanLength,
    timeoutMs: testCase.timeoutMs,
    branchOverTiedConditions: testCase.branch,
    clock: () => ticks++,
    signal: controller.signal,
  }));
  const outcome = plan(state, schemas, goal, options);
  if (outcome.kind === "failure") {
    return outcome.failureKind === "ungroundPlanStep" ? "ungroundPlanStep" : "other";
  }
  // The plan's own helpers must not throw either, against the start state and a perturbed one.
  outcome.plan.simulate(state);
  outcome.plan.validate(state);
  outcome.plan.simulate(State.empty());
  outcome.plan.validate(State.empty());
  return "success";
}

Deno.test("property: plan, simulate, and validate never throw on generated domains", () => {
  fc.assert(fc.property(caseArb, (testCase) => void run(testCase)), { numRuns: 500 });
});

Deno.test("the generator reaches success, ungrounded, and other outcomes", () => {
  const counts = { success: 0, ungroundPlanStep: 0, other: 0 };
  for (const testCase of fc.sample(caseArb, { numRuns: 500, seed: 1 })) counts[run(testCase)]++;
  assert.ok(counts.success > 0, JSON.stringify(counts));
  assert.ok(counts.ungroundPlanStep > 0, JSON.stringify(counts));
  assert.ok(counts.other > 0, JSON.stringify(counts));
});
