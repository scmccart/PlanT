import assert from "node:assert/strict";
import { State } from "../../src/fact_store/state.ts";
import { Cost } from "../../src/planner/cost.ts";
import { Goal } from "../../src/planner/goal.ts";
import { Plan, PlanStep, type PlanValidity } from "../../src/planner/plan.ts";
import { Fact, GroundFact } from "../../src/unification/fact.ts";
import type { Result } from "../../src/unification/result.ts";
import { Constant, type Term, Variable } from "../../src/unification/term.ts";

function unwrap<T, E extends { message: string }>(r: Result<T, E>): T {
  if (!r.ok) throw new Error(`unexpected err: ${r.error.message}`);
  return r.value;
}
const gfact = (functor: string, ...args: string[]) =>
  unwrap(GroundFact.create(functor, args.map((a) => unwrap(Constant.string(a)))));
const pattern = (functor: string, ...args: Term[]) => unwrap(Fact.create(functor, args));
const cost = (n: number) => unwrap(Cost.create(n));
const c = (s: string) => unwrap(Constant.string(s));

const axeAvailable = gfact("axeAvailable");
const hasAxe = gfact("hasAxe");
const mature = (t: string) => gfact("mature", t);
const log = (t: string) => gfact("log", t);
const felled = (t: string) => gfact("felled", t);
const hasFirewood = gfact("hasFirewood");

const getAxe = () =>
  unwrap(PlanStep.create({
    schemaName: "GetAxe",
    preconditions: [axeAvailable],
    addList: [hasAxe],
    cost: cost(2),
  }));
const chopLog = (t: string) =>
  unwrap(PlanStep.create({
    schemaName: "ChopLog",
    arguments: [c(t)],
    preconditions: [mature(t), hasAxe],
    addList: [log(t), felled(t)],
    deleteList: [mature(t)],
    cost: cost(4),
  }));
const makeFirewood = (t: string) =>
  unwrap(PlanStep.create({
    schemaName: "MakeFirewood",
    arguments: [c(t)],
    preconditions: [log(t)],
    addList: [hasFirewood],
    deleteList: [log(t)],
    cost: cost(1),
  }));
const initialState = () => State.fromFacts([mature("oak3"), mature("birch7"), axeAvailable]);
const firewoodPlan = () =>
  Plan.create(
    [getAxe(), chopLog("oak3"), makeFirewood("oak3")],
    Goal.of([pattern("hasFirewood")]),
    cost(7),
  );

// --- PlanStep ---

Deno.test("PlanStep.create round-trips all components", () => {
  const step = chopLog("oak3");
  assert.equal(step.schemaName, "ChopLog");
  assert.deepEqual(step.arguments.map(String), ["oak3"]);
  assert.ok(step.preconditions[0].equals(mature("oak3")));
  assert.ok(step.preconditions[1].equals(hasAxe));
  assert.equal(step.addList.length, 2);
  assert.ok(step.deleteList[0].equals(mature("oak3")));
  assert.ok(step.cost.equals(cost(4)));
});

Deno.test("PlanStep.create rejects empty or whitespace names and defaults lists to empty", () => {
  for (const schemaName of ["", "   "]) {
    const r = PlanStep.create({ schemaName, cost: cost(1) });
    assert.ok(!r.ok);
    assert.equal(r.error.kind, "emptySymbol");
  }
  const bare = unwrap(PlanStep.create({ schemaName: "X", cost: cost(1) }));
  assert.equal(bare.arguments.length + bare.preconditions.length, 0);
});

Deno.test("PlanStep copies and freezes its arrays", () => {
  const pre = [mature("oak3")];
  const step = unwrap(PlanStep.create({ schemaName: "X", preconditions: pre, cost: cost(1) }));
  pre.push(hasAxe);
  assert.equal(step.preconditions.length, 1);
  assert.ok(Object.isFrozen(step));
  assert.ok(Object.isFrozen(step.preconditions));
  assert.ok(Object.isFrozen(step.arguments));
  assert.ok(Object.isFrozen(step.addList));
  assert.ok(Object.isFrozen(step.deleteList));
});

Deno.test("PlanStep equality is structural", () => {
  assert.ok(chopLog("oak3").equals(chopLog("oak3")));
  assert.ok(!chopLog("oak3").equals(chopLog("birch7")));
  const a = unwrap(PlanStep.create({ schemaName: "C", cost: cost(4) }));
  const b = unwrap(PlanStep.create({ schemaName: "C", cost: cost(5) }));
  assert.ok(!a.equals(b));
  const d = unwrap(PlanStep.create({
    schemaName: "G",
    preconditions: [axeAvailable],
    cost: cost(2),
  }));
  const e = unwrap(PlanStep.create({
    schemaName: "G",
    preconditions: [gfact("other")],
    cost: cost(2),
  }));
  assert.ok(!d.equals(e));
});

Deno.test("PlanStep toString renders reference notation", () => {
  assert.equal(getAxe().toString(), "GetAxe");
  assert.equal(chopLog("oak3").toString(), "ChopLog(oak3)");
  const move = unwrap(PlanStep.create({
    schemaName: "MoveTo",
    arguments: [c("agent"), c("camp")],
    cost: cost(1),
  }));
  assert.equal(move.toString(), "MoveTo(agent, camp)");
});

// --- Plan ---

Deno.test("Plan.create round-trips components, copies and freezes steps", () => {
  const steps = [getAxe(), chopLog("oak3")];
  const goal = Goal.of([pattern("hasFirewood")]);
  const plan = Plan.create(steps, goal, cost(6));
  steps.push(getAxe());
  assert.equal(plan.steps.length, 2);
  assert.equal(plan.goal, goal);
  assert.ok(plan.totalCost.equals(cost(6)));
  assert.ok(Object.isFrozen(plan));
  assert.ok(Object.isFrozen(plan.steps));
});

Deno.test("Plan.isEmpty", () => {
  assert.ok(Plan.create([], Goal.of([pattern("a")]), Cost.ZERO).isEmpty);
  assert.ok(!firewoodPlan().isEmpty);
});

Deno.test("Plan equality is structural over steps, goal and cost", () => {
  const goal = Goal.of([pattern("hasFirewood")]);
  const a = Plan.create([getAxe()], goal, cost(2));
  assert.ok(a.equals(Plan.create([getAxe()], goal, cost(2))));
  assert.ok(!a.equals(Plan.create([getAxe(), chopLog("oak3")], goal, cost(2))));
  assert.ok(!a.equals(Plan.create([getAxe()], goal, cost(3))));
  assert.ok(!a.equals(Plan.create([getAxe()], Goal.of([pattern("hasAxe")]), cost(2))));
});

Deno.test("Plan toString joins steps with arrows; empty plan has its marker", () => {
  assert.equal(firewoodPlan().toString(), "GetAxe → ChopLog(oak3) → MakeFirewood(oak3)");
  const single = Plan.create([getAxe()], Goal.of([pattern("hasAxe")]), cost(2));
  assert.equal(single.toString(), "GetAxe");
  const empty = Plan.create([], Goal.of([pattern("axeAvailable")]), Cost.ZERO);
  assert.equal(empty.toString(), "∅ (goal already satisfied)");
});

// --- simulate ---

Deno.test("simulate happy path: trace matches hand-computed transitions and satisfies goal", () => {
  const plan = firewoodPlan();
  const initial = initialState();
  const r = plan.simulate(initial);
  assert.ok(r.ok);
  const trace = r.value;
  assert.equal(trace.states.length, plan.steps.length + 1);
  assert.equal(trace.finalState, trace.states[trace.states.length - 1]);
  let expected = initial;
  assert.ok(trace.states[0].equals(expected));
  plan.steps.forEach((step, i) => {
    expected = expected.apply(step.deleteList, step.addList);
    assert.ok(trace.states[i + 1].equals(expected));
  });
  assert.ok(plan.goal.isSatisfiedBy(trace.finalState) !== undefined);
});

Deno.test("simulate failure at step 0 reports missing fact and only the starting state", () => {
  const plan = firewoodPlan();
  const broken = initialState().remove(axeAvailable);
  const r = plan.simulate(broken);
  assert.ok(!r.ok);
  const f = r.error;
  assert.equal(f.failedStepIndex, 0);
  assert.equal(f.failedStep, plan.steps[0]);
  assert.deepEqual(f.missingPreconditions.map(String), [axeAvailable.toString()]);
  assert.equal(f.statesBeforeFailure.length, 1);
  assert.ok(f.statesBeforeFailure[0].equals(broken));
});

Deno.test("simulate deeper failure reports the first failing step and partial prefix", () => {
  const plan = firewoodPlan();
  const broken = initialState().remove(mature("oak3"));
  const r = plan.simulate(broken);
  assert.ok(!r.ok);
  assert.equal(r.error.failedStepIndex, 1);
  assert.equal(r.error.failedStep, plan.steps[1]);
  assert.deepEqual(r.error.missingPreconditions.map(String), [mature("oak3").toString()]);
  assert.equal(r.error.statesBeforeFailure.length, 2);
  assert.ok(r.error.statesBeforeFailure[1].equals(
    broken.apply(plan.steps[0].deleteList, plan.steps[0].addList),
  ));
});

Deno.test("simulate reports every missing precondition of the failing step", () => {
  const plan = Plan.create([chopLog("oak3")], Goal.of([pattern("log", c("oak3"))]), cost(4));
  const r = plan.simulate(State.empty());
  assert.ok(!r.ok);
  assert.equal(r.error.missingPreconditions.length, 2);
});

Deno.test("simulate and validate do not mutate inputs; repeated calls agree", () => {
  const plan = firewoodPlan();
  const initial = initialState();
  const first = plan.simulate(initial);
  const second = plan.simulate(initial);
  assert.ok(first.ok && second.ok);
  assert.equal(first.value.states.length, second.value.states.length);
  assert.ok(first.value.finalState.equals(second.value.finalState));
  assert.ok(initial.equals(initialState()));
  assert.equal(plan.steps.length, 3);
  assert.ok(plan.totalCost.equals(cost(7)));
  assert.deepEqual(plan.validate(initial), plan.validate(initial));
  assert.ok(initial.equals(initialState()));
  assert.ok(Object.isFrozen(first.value));
  assert.ok(Object.isFrozen(first.value.states));
});

Deno.test("simulate of an empty plan yields just the starting state", () => {
  const plan = Plan.create([], Goal.of([pattern("axeAvailable")]), Cost.ZERO);
  const initial = initialState();
  const r = plan.simulate(initial);
  assert.ok(r.ok);
  assert.equal(r.value.states.length, 1);
  assert.ok(r.value.finalState.equals(initial));
});

// --- validate ---

Deno.test("validate against the original state is valid", () => {
  assert.deepEqual(firewoodPlan().validate(initialState()), { kind: "valid" });
});

Deno.test("validate names the first failing step and missing condition", () => {
  const v = firewoodPlan().validate(initialState().remove(mature("oak3")));
  assert.equal(v.kind, "preconditionsNotMet");
  assert.ok(v.kind === "preconditionsNotMet");
  assert.equal(v.firstFailingStep, 1);
  assert.deepEqual(v.missing.map(String), [mature("oak3").toString()]);
});

Deno.test("validate reports a drifted goal-protected condition as goalNotSatisfied", () => {
  const goal = Goal.of([pattern("hasFirewood"), pattern("dayIsSunny")]);
  const plan = Plan.create(
    [getAxe(), chopLog("oak3"), makeFirewood("oak3")],
    goal,
    cost(7),
  );
  const drifted = initialState();
  const v: PlanValidity = plan.validate(drifted);
  assert.ok(v.kind === "goalNotSatisfied");
  assert.deepEqual(v.missing.map(String), [pattern("dayIsSunny").toString()]);
  assert.ok(plan.simulate(drifted).ok);
});

Deno.test("validate reports every condition when each matches but the conjunction fails", () => {
  const x = unwrap(Variable.create("x"));
  const state = State.fromFacts([mature("oak3"), felled("birch7")]);
  const goal = Goal.of([pattern("mature", x), pattern("felled", x)]);
  const v = Plan.create([], goal, Cost.ZERO).validate(state);
  assert.ok(v.kind === "goalNotSatisfied");
  assert.equal(v.missing.length, 2);
  assert.ok(v.missing.every((m, i) => m.equals(goal.conditions[i])));
});

Deno.test("validate of an empty plan is valid iff the goal holds", () => {
  const plan = Plan.create([], Goal.of([pattern("axeAvailable")]), Cost.ZERO);
  assert.deepEqual(plan.validate(initialState()), { kind: "valid" });
  const v = plan.validate(initialState().remove(axeAvailable));
  assert.ok(v.kind === "goalNotSatisfied");
  assert.deepEqual(v.missing.map(String), [pattern("axeAvailable").toString()]);
});

Deno.test("validate and simulate agree on the invalid side", () => {
  const broken = initialState().remove(mature("oak3"));
  assert.notEqual(firewoodPlan().validate(broken).kind, "valid");
  assert.equal(firewoodPlan().simulate(broken).ok, false);
});

Deno.test("simulate reports multiple missing preconditions in declared order", () => {
  const step = unwrap(PlanStep.create({
    schemaName: "S",
    preconditions: [gfact("c"), gfact("a"), gfact("b")],
    cost: cost(1),
  }));
  const plan = Plan.create([step], Goal.of([pattern("a")]), cost(1));
  const r = plan.simulate(State.fromFacts([gfact("a")]));
  assert.ok(!r.ok);
  assert.deepEqual(r.error.missingPreconditions.map(String), ["c", "b"]);
  const v = plan.validate(State.fromFacts([gfact("a")]));
  assert.ok(v.kind === "preconditionsNotMet");
  assert.deepEqual(v.missing.map(String), ["c", "b"]);
});
