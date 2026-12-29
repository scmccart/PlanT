// Setup (planner design "Forward Progression", "Setup"): lists the ground steps that can ever apply
// when deletes are ignored, drops those that cannot contribute to the goal, prices the rest, and
// hands the search a `Problem` in which every fact, step and object is a number.

import type { State } from "../../fact_store/state.ts";
import { compareConstants, type Fact, GroundFact } from "../../unification/fact.ts";
import { type Constant, isVariable, keyOf, type Variable } from "../../unification/term.ts";
import { checkCandidate, type CheckpointOptions } from "../checkpoint.ts";
import { Cost } from "../cost.ts";
import type { Goal } from "../goal.ts";
import { PlanStep } from "../plan.ts";
import { type OperatorSchema, plainAdds, StepArguments } from "../schema.ts";
import { Alike } from "./alike.ts";

/** The number standing for a slot that has no value yet. No constant has it. */
export const UNBOUND = -1;

/** How setup ended when it did not end in a {@link Problem}. */
export interface SetupFailure {
  readonly kind: "cancelled" | "timeoutReached" | "groundStepLimitReached" | "searchExhausted";
  /** The number of ground steps held when it ended. */
  readonly groundSteps: number;
}

type Stop = SetupFailure["kind"] | undefined;

/** What setup reads of the call's options, and the call's start time. */
export interface Guard {
  readonly options: CheckpointOptions & { readonly maxGroundSteps: number | undefined };
  readonly start: number;
}

/** An argument of a pattern: a constant's number, or the slot of a variable as `-(slot + 1)`. */
export type Arg = number;

export const isSlot = (arg: Arg): boolean => arg < 0;
const slotArg = (slot: number): Arg => -(slot + 1);
export const slotOf = (arg: Arg): number => -arg - 1;

export interface Pattern {
  readonly functorName: string;
  /** The number of the functor at this arity. */
  readonly functor: number;
  readonly args: ReadonlyArray<Arg>;
}

/**
 * An operator with its variables replaced by slots. The parameters come first, in order, then the
 * other variables in the order in which the preconditions first use them. So comparing two steps
 * of one operator by their values, slot by slot, is the design's step order.
 */
export interface Operator {
  readonly slots: ReadonlyArray<Variable>;
  /** The slot of each parameter. */
  readonly parameters: ReadonlyArray<number>;
  readonly needs: ReadonlyArray<Pattern>;
  readonly adds: ReadonlyArray<Pattern>;
  readonly deletes: ReadonlyArray<Pattern>;
}

/** The constants and the facts met so far, numbered in the order they were met. */
export class Facts {
  readonly constants: Constant[] = [];
  readonly #constantIds = new Map<string, number>();
  readonly #functorIds = new Map<string, number>();
  readonly #functors: number[] = [];
  readonly #args: number[][] = [];
  readonly #ids = new Map<string, number>();
  readonly byFunctor: number[][] = [];
  readonly #byArgument = new Map<string, number[]>();
  /** The start facts are the first ones. */
  startCount = 0;

  constant(constant: Constant): number {
    const key = keyOf(constant);
    let id = this.#constantIds.get(key);
    if (id === undefined) {
      id = this.constants.length;
      this.constants.push(constant);
      this.#constantIds.set(key, id);
    }
    return id;
  }

  functor(name: string, arity: number): number {
    const key = `${arity}/${name}`;
    let id = this.#functorIds.get(key);
    if (id === undefined) {
      id = this.byFunctor.length;
      this.#functorIds.set(key, id);
      this.byFunctor.push([]);
    }
    return id;
  }

  add(functor: number, args: number[]): number {
    const key = `${functor}:${args.join(",")}`;
    const known = this.#ids.get(key);
    if (known !== undefined) return known;
    const id = this.#functors.length;
    this.byFunctor[functor].push(id);
    for (let position = 0; position < args.length; position++) {
      const at = `${functor},${position},${args[position]}`;
      const list = this.#byArgument.get(at);
      if (list === undefined) this.#byArgument.set(at, [id]);
      else list.push(id);
    }
    this.#functors.push(functor);
    this.#args.push(args);
    this.#ids.set(key, id);
    return id;
  }

  get length(): number {
    return this.#functors.length;
  }

  functorOf(fact: number): number {
    return this.#functors[fact];
  }

  argsOf(fact: number): ReadonlyArray<number> {
    return this.#args[fact];
  }

  /** The number of the fact, or `undefined` when it has not been met. */
  find(functor: number, args: ReadonlyArray<number>): number | undefined {
    return this.#ids.get(`${functor}:${args.join(",")}`);
  }

  /** Whether the start state holds this fact. */
  isStartFact(functor: number, args: ReadonlyArray<number>): boolean {
    const id = this.find(functor, args);
    return id !== undefined && id < this.startCount;
  }

  pattern(fact: Fact, slots: Variable[]): Pattern {
    const functor = this.functor(fact.functor, fact.arity);
    const args = fact.args.map((term) =>
      isVariable(term) ? slotArg(slot(term, slots)) : this.constant(term),
    );
    return { functorName: fact.functor, functor, args };
  }

  operator(schema: OperatorSchema): Operator {
    const slots: Variable[] = [];
    const parameters = schema.parameters.map((parameter) => slot(parameter, slots));
    const patterns = (facts: ReadonlyArray<Fact>): Pattern[] =>
      facts.map((fact) => this.pattern(fact, slots));
    const needs = patterns(schema.preconditions);
    const adds = patterns(plainAdds(schema));
    const deletes = patterns(schema.deleteList);
    return { slots, parameters, needs, adds, deletes };
  }

  /** The fewest facts that can match `pattern` under `values`, by one bound argument or by none. */
  candidates(pattern: Pattern, values: ReadonlyArray<number>): ReadonlyArray<number> {
    let best: ReadonlyArray<number> = this.byFunctor[pattern.functor];
    for (let position = 0; position < pattern.args.length; position++) {
      const constant = argValue(pattern.args[position], values);
      if (constant === UNBOUND) continue;
      const matching = this.#byArgument.get(`${pattern.functor},${position},${constant}`) ?? [];
      if (matching.length < best.length) best = matching;
    }
    return best;
  }
}

function slot(variable: Variable, slots: Variable[]): number {
  const key = keyOf(variable);
  const known = slots.findIndex((other) => keyOf(other) === key);
  if (known >= 0) return known;
  slots.push(variable);
  return slots.length - 1;
}

const argValue = (arg: Arg, values: ReadonlyArray<number>): number =>
  isSlot(arg) ? values[slotOf(arg)] : arg;

const instantiate = (pattern: Pattern, values: ReadonlyArray<number>): number[] =>
  pattern.args.map((arg) => argValue(arg, values));

// Matches `args` against a ground fact's, giving values to slots that have none and listing those
// slots in `trail`. On a mismatch the slots given so far stay in `trail` for the caller to undo.
function bind(
  args: ReadonlyArray<Arg>,
  fact: ReadonlyArray<number>,
  values: number[],
  trail: number[],
): boolean {
  for (let i = 0; i < args.length; i++) {
    const arg = args[i];
    const constant = fact[i];
    if (!isSlot(arg)) {
      if (arg !== constant) return false;
      continue;
    }
    const at = slotOf(arg);
    if (values[at] === UNBOUND) {
      values[at] = constant;
      trail.push(at);
    } else if (values[at] !== constant) {
      return false;
    }
  }
  return true;
}

function unbind(values: number[], trail: number[], keep: number): void {
  while (trail.length > keep) values[trail.pop() as number] = UNBOUND;
}

// The ground steps found by reaching, before any is dropped. The lists lie end to end: step `i`
// has its values from `valuesAt[i]`, one for each slot of its operator, and so on.
class Found {
  readonly operator: number[] = [];
  readonly valuesAt: number[] = [];
  readonly values: number[] = [];
  readonly needsAt: number[] = [];
  readonly needs: number[] = [];
  readonly addsAt: number[] = [];
  readonly adds: number[] = [];
  readonly #operators: ReadonlyArray<Operator>;

  constructor(operators: ReadonlyArray<Operator>) {
    this.#operators = operators;
  }

  get length(): number {
    return this.operator.length;
  }

  valuesOf(step: number): number[] {
    const at = this.valuesAt[step];
    return this.values.slice(at, at + this.#operators[this.operator[step]].slots.length);
  }

  needsOf(step: number): number[] {
    const at = this.needsAt[step];
    return this.needs.slice(at, at + this.#operators[this.operator[step]].needs.length);
  }

  addsOf(step: number): number[] {
    const at = this.addsAt[step];
    return this.adds.slice(at, at + this.#operators[this.operator[step]].adds.length);
  }
}

// One precondition being matched by a join, and how far through its candidates the join is.
interface Frame {
  readonly need: number;
  readonly candidates: ReadonlyArray<number>;
  next: number;
  readonly depth: number;
}

// Finds the matches of one operator whose newest fact is `newest`, matched by the precondition at
// `position`. Every other precondition is matched by an older fact, or by `newest` itself when it
// comes after `position`. So a match is found once, at the first precondition that its newest fact
// matches, and no step is found twice.
class Join {
  readonly #facts: Facts;
  readonly #operator: Operator;
  readonly #operatorId: number;
  readonly #newest: number;
  readonly #position: number;
  readonly #guard: Guard;
  readonly #found: Found;
  readonly #values: number[];
  readonly #matched: number[];
  readonly #trail: number[] = [];

  constructor(
    facts: Facts,
    operator: Operator,
    operatorId: number,
    newest: number,
    position: number,
    guard: Guard,
    found: Found,
  ) {
    this.#facts = facts;
    this.#operator = operator;
    this.#operatorId = operatorId;
    this.#newest = newest;
    this.#position = position;
    this.#guard = guard;
    this.#found = found;
    this.#values = new Array<number>(operator.slots.length).fill(UNBOUND);
    this.#matched = new Array<number>(operator.needs.length).fill(UNBOUND);
  }

  run(): Stop {
    const stop = checkCandidate(this.#guard.options, this.#guard.start);
    if (stop !== undefined) return stop;
    const pattern = this.#operator.needs[this.#position];
    const args = this.#facts.argsOf(this.#newest);
    if (!bind(pattern.args, args, this.#values, this.#trail)) return undefined;
    this.#matched[this.#position] = this.#newest;
    return this.#extend();
  }

  // Depth-first over the preconditions still to match, on an explicit stack: an operator may have
  // any number of preconditions, and the planner never overflows the call stack.
  #extend(): Stop {
    const stack: Frame[] = [];
    const stop = this.#descend(stack);
    if (stop !== undefined) return stop;
    while (stack.length > 0) {
      const frame = stack[stack.length - 1];
      this.#matched[frame.need] = UNBOUND;
      unbind(this.#values, this.#trail, frame.depth);
      const fact = frame.candidates[frame.next++];
      // Ascending, so the rest are too new as well.
      if (
        fact === undefined ||
        fact > this.#newest ||
        (fact === this.#newest && frame.need < this.#position)
      ) {
        stack.pop();
        continue;
      }
      const stopped = checkCandidate(this.#guard.options, this.#guard.start);
      if (stopped !== undefined) return stopped;
      const pattern = this.#operator.needs[frame.need];
      if (!bind(pattern.args, this.#facts.argsOf(fact), this.#values, this.#trail)) continue;
      this.#matched[frame.need] = fact;
      const deeper = this.#descend(stack);
      if (deeper !== undefined) return deeper;
    }
    return undefined;
  }

  // Goes on to the precondition with the fewest facts to try, or keeps the match when none is left.
  // The order changes how much work the join does and never what it finds.
  #descend(stack: Frame[]): Stop {
    let best: Frame | undefined;
    for (let need = 0; need < this.#operator.needs.length; need++) {
      if (this.#matched[need] !== UNBOUND) continue;
      const candidates = this.#facts.candidates(this.#operator.needs[need], this.#values);
      if (best === undefined || candidates.length < best.candidates.length) {
        best = { need, candidates, next: 0, depth: this.#trail.length };
      }
    }
    if (best === undefined) return this.keep();
    stack.push(best);
    return undefined;
  }

  keep(): Stop {
    const found = this.#found;
    if (this.#guard.options.maxGroundSteps === found.length) return "groundStepLimitReached";
    found.operator.push(this.#operatorId);
    found.valuesAt.push(found.values.length);
    for (const value of this.#values) found.values.push(value);
    found.needsAt.push(found.needs.length);
    for (const fact of this.#matched) found.needs.push(fact);
    return undefined;
  }
}

// Steps 1 and 2 of setup: every ground step that applies when deletes are ignored.
function reach(facts: Facts, operators: ReadonlyArray<Operator>, found: Found, guard: Guard): Stop {
  // The preconditions that each functor's facts can match.
  const users: Array<Array<readonly [operator: number, position: number]>> = facts.byFunctor.map(
    () => [],
  );
  for (const [id, operator] of operators.entries()) {
    for (const [position, need] of operator.needs.entries())
      users[need.functor].push([id, position]);
  }

  // An operator with no precondition has no variable either, since the strategy refuses a
  // parameter that no precondition binds. It is one step, which always applies.
  for (const [id, operator] of operators.entries()) {
    if (operator.needs.length > 0) continue;
    const stop =
      checkCandidate(guard.options, guard.start) ??
      new Join(facts, operator, id, 0, 0, guard, found).keep();
    if (stop !== undefined) return stop;
  }
  addEffects(facts, operators, found);

  for (let newest = 0; newest < facts.length; newest++) {
    for (const [id, position] of users[facts.functorOf(newest)]) {
      const stop = new Join(facts, operators[id], id, newest, position, guard, found).run();
      if (stop !== undefined) return stop;
    }
    addEffects(facts, operators, found);
  }
  return undefined;
}

// Adds the effects of the steps found since the last call to the facts reached.
function addEffects(facts: Facts, operators: ReadonlyArray<Operator>, found: Found): void {
  for (let step = found.addsAt.length; step < found.length; step++) {
    const values = found.valuesOf(step);
    found.addsAt.push(found.adds.length);
    for (const add of operators[found.operator[step]].adds) {
      found.adds.push(facts.add(add.functor, instantiate(add, values)));
    }
  }
}

// Step 4 of setup: the steps that can contribute to the goal.
function contributing(
  facts: Facts,
  found: Found,
  goalMatches: ReadonlyArray<ReadonlyArray<number>>,
): boolean[] {
  const adders: number[][] = Array.from({ length: facts.length }, () => []);
  for (let step = 0; step < found.length; step++) {
    for (const fact of found.addsOf(step)) adders[fact].push(step);
  }
  const wanted = new Array<boolean>(facts.length).fill(false);
  const kept = new Array<boolean>(found.length).fill(false);
  const queue: number[] = [];
  for (const matching of goalMatches) for (const fact of matching) queue.push(fact);
  while (queue.length > 0) {
    const fact = queue.pop() as number;
    if (wanted[fact]) continue;
    wanted[fact] = true;
    for (const step of adders[fact]) {
      if (kept[step]) continue;
      kept[step] = true;
      for (const need of found.needsOf(step)) queue.push(need);
    }
  }
  return kept;
}

/** One kept ground step. */
export interface Step {
  /** Position of its operator in the schema set. */
  readonly schema: number;
  /** The constant of each of the operator's variables, in slot order (see {@link Operator}). */
  readonly values: ReadonlyArray<number>;
  readonly cost: number;
  /** Its distinct changeable preconditions, in the order the operator first lists them. */
  readonly needs: ReadonlyArray<number>;
  /** The changeable facts it makes true, ascending. */
  readonly adds: ReadonlyArray<number>;
  /** The changeable facts it makes false, ascending, without any that it also adds. */
  readonly deletes: ReadonlyArray<number>;
  /** The interchangeable object it names when it names exactly one distinct one, or -1. */
  member: number;
}

/** One goal condition, with every reached fact that matches it on its own and can hold. */
export interface Condition {
  readonly args: ReadonlyArray<Arg>;
  /** A fact is `-1` when it is fixed, and then it holds in every state. */
  readonly matches: ReadonlyArray<{ readonly fact: number; readonly args: ReadonlyArray<number> }>;
  /** Whether a fixed fact matches it, so that it is matched in every state. */
  readonly always: boolean;
}

/**
 * A planning problem with only what the search needs. Facts are numbered from zero, and only
 * changeable facts have a number: a fixed fact has the same truth in every state.
 */
export interface Problem {
  /** In step order. */
  readonly steps: ReadonlyArray<Step>;
  readonly factCount: number;
  /** The changeable facts of the start state, ascending. */
  readonly start: ReadonlyArray<number>;
  readonly conditions: ReadonlyArray<Condition>;
  readonly goalSlots: number;
  /** The conditions that each changeable fact matches. */
  readonly conditionsOf: ReadonlyArray<ReadonlyArray<number>>;
  /** The steps that need each changeable fact. */
  readonly neededBy: ReadonlyArray<ReadonlyArray<number>>;
  readonly alike: Alike;
  readonly groundSteps: number;
  readonly constants: ReadonlyArray<Constant>;
  readonly operators: ReadonlyArray<Operator>;
}

/**
 * Whether one binding of the goal's variables makes every condition a fact of the state whose
 * facts `holds` marks. Conditions that share variables can take exponentially many tries, so each
 * one is a checkpoint. It backtracks on an explicit stack, so a goal may have any length.
 */
export function isSatisfied(
  problem: Problem,
  holds: Uint8Array,
  options: CheckpointOptions,
  start: number,
): boolean | "cancelled" | "timeoutReached" {
  const { conditions } = problem;
  if (conditions.length === 0) return true;
  const values = new Array<number>(problem.goalSlots).fill(UNBOUND);
  const trail: number[] = [];
  // `next[i]` is the next match to try for condition `i`, and `depth[i]` the trail before it.
  const next = [0];
  const depth = [0];
  while (next.length > 0) {
    const position = next.length - 1;
    const condition = conditions[position];
    unbind(values, trail, depth[position]);
    const found = condition.matches[next[position]++];
    if (found === undefined) {
      next.pop();
      depth.pop();
      continue;
    }
    if (found.fact >= 0 && holds[found.fact] !== 1) continue;
    const stop = checkCandidate(options, start);
    if (stop !== undefined) return stop;
    if (!bind(condition.args, found.args, values, trail)) continue;
    if (position === conditions.length - 1) return true;
    next.push(0);
    depth.push(trail.length);
  }
  return false;
}

/**
 * Runs setup. `detectAlike` is false only in tests, which check that grouping interchangeable
 * objects changes no answer.
 */
export function prepare(
  initial: State,
  schemas: ReadonlyArray<OperatorSchema>,
  goal: Goal,
  guard: Guard,
  detectAlike: boolean,
): { readonly problem: Problem } | { readonly failure: SetupFailure } {
  const facts = new Facts();
  for (const fact of initial.facts()) {
    const functor = facts.functor(fact.functor, fact.arity);
    facts.add(
      functor,
      fact.args.map((c) => facts.constant(c)),
    );
  }
  facts.startCount = facts.length;
  const operators = schemas.map((schema) => facts.operator(schema));
  const goalSlots: Variable[] = [];
  const goalPatterns = goal.conditions.map((condition) => facts.pattern(condition, goalSlots));

  const found = new Found(operators);
  const reached = reach(facts, operators, found, guard);
  const groundSteps = found.length;
  const failed = (kind: SetupFailure["kind"]): { failure: SetupFailure } => ({
    failure: { kind, groundSteps },
  });
  if (reached !== undefined) return failed(reached);

  // Step 3: each condition on its own must match a reached fact.
  const goalMatches: number[][] = [];
  for (const pattern of goalPatterns) {
    const matching = facts.byFunctor[pattern.functor].filter((fact) => {
      const values = new Array<number>(goalSlots.length).fill(UNBOUND);
      return bind(pattern.args, facts.argsOf(fact), values, []);
    });
    if (matching.length === 0) return failed("searchExhausted");
    goalMatches.push(matching);
  }

  const kept = contributing(facts, found, goalMatches);

  // Step order: operators in registration order, then the values, slot by slot.
  const rank = canonicalRanks(facts.constants);
  const order: number[] = [];
  for (let step = 0; step < found.length; step++) if (kept[step]) order.push(step);
  order.sort((a, b) => {
    const byOperator = found.operator[a] - found.operator[b];
    if (byOperator !== 0) return byOperator;
    const [first, second] = [found.valuesAt[a], found.valuesAt[b]];
    const slots = operators[found.operator[a]].slots.length;
    for (let i = 0; i < slots; i++) {
      const byValue = rank[found.values[first + i]] - rank[found.values[second + i]];
      if (byValue !== 0) return byValue;
    }
    return 0;
  });

  // A fact is changeable when a kept step adds or deletes it. Deleting a fact that is never
  // reached changes nothing.
  const reachedDeletes = (step: number): number[] => {
    const values = found.valuesOf(step);
    const deletes: number[] = [];
    for (const pattern of operators[found.operator[step]].deletes) {
      const fact = facts.find(pattern.functor, instantiate(pattern, values));
      if (fact !== undefined) deletes.push(fact);
    }
    return deletes;
  };
  const number = new Array<number>(facts.length).fill(UNBOUND);
  let changeable = 0;
  const changeableFacts: number[] = [];
  const deletesOf = order.map((step) => {
    const deletes = reachedDeletes(step);
    for (const list of [found.addsOf(step), deletes]) {
      for (const fact of list) {
        if (number[fact] !== UNBOUND) continue;
        number[fact] = changeable++;
        changeableFacts.push(fact);
      }
    }
    return deletes;
  });

  const ascending = (list: ReadonlyArray<number>): number[] =>
    [...new Set(list.map((fact) => number[fact]))].sort((a, b) => a - b);

  const steps: Step[] = [];
  for (const [position, step] of order.entries()) {
    const schema = found.operator[step];
    const values = found.valuesOf(step);
    const priced = price(schemas[schema], operators[schema], values, facts, initial, guard);
    if (typeof priced !== "number") return failed(priced.stop);
    const needs = new Set<number>();
    for (const fact of found.needsOf(step)) {
      // A fixed precondition holds in every state: it is wanted, so were it not a start fact a
      // kept step would add it.
      if (number[fact] !== UNBOUND) needs.add(number[fact]);
    }
    const adds = ascending(found.addsOf(step));
    const added = new Set(adds);
    steps.push({
      schema,
      values,
      cost: priced,
      needs: [...needs],
      adds,
      deletes: ascending(deletesOf[position]).filter((fact) => !added.has(fact)),
      member: -1,
    });
  }

  let alike = Alike.none();
  if (detectAlike) {
    const detected = Alike.detect(
      facts,
      operators,
      goalPatterns,
      (schema) => schemas[schema].cost.kind === "computed",
      steps,
      changeableFacts,
      rank,
      guard,
    );
    if (typeof detected === "string") return failed(detected);
    alike = detected;
  }

  const conditions: Condition[] = goalPatterns.map((pattern, i) => {
    const matches = goalMatches[i]
      // A fixed fact that is not a start fact holds in no state.
      .filter((fact) => number[fact] !== UNBOUND || fact < facts.startCount)
      .map((fact) => ({ fact: number[fact], args: facts.argsOf(fact) }));
    return { args: pattern.args, matches, always: matches.some((m) => m.fact === UNBOUND) };
  });

  const start: number[] = [];
  for (let fact = 0; fact < facts.startCount; fact++) {
    if (number[fact] !== UNBOUND) start.push(number[fact]);
  }
  start.sort((a, b) => a - b);

  const conditionsOf: number[][] = Array.from({ length: changeable }, () => []);
  for (const [id, condition] of conditions.entries()) {
    for (const { fact } of condition.matches) if (fact !== UNBOUND) conditionsOf[fact].push(id);
  }
  const neededBy: number[][] = Array.from({ length: changeable }, () => []);
  for (const [id, step] of steps.entries()) {
    for (const fact of step.needs) neededBy[fact].push(id);
  }

  return {
    problem: {
      steps,
      factCount: changeable,
      start,
      conditions,
      goalSlots: goalSlots.length,
      conditionsOf,
      neededBy,
      alike,
      groundSteps,
      constants: facts.constants,
      operators,
    },
  };
}

// Step 5 of setup, for one step.
function price(
  schema: OperatorSchema,
  operator: Operator,
  values: ReadonlyArray<number>,
  facts: Facts,
  initial: State,
  guard: Guard,
): number | { readonly stop: "cancelled" | "timeoutReached" } {
  if (schema.cost.kind === "static") return schema.cost.cost.value;
  const stop = checkCandidate(guard.options, guard.start);
  if (stop !== undefined) return { stop };
  const args = StepArguments.of(
    schema.parameters.map(
      (parameter, i) => [parameter, facts.constants[values[operator.parameters[i]]]] as const,
    ),
  );
  return schema.cost.evaluate(args, initial).value;
}

// Each constant's place in the canonical order of constants.
function canonicalRanks(constants: ReadonlyArray<Constant>): number[] {
  const order = constants.map((_, i) => i);
  order.sort((a, b) => compareConstants(constants[a], constants[b]));
  const rank = new Array<number>(constants.length).fill(0);
  for (const [place, constant] of order.entries()) rank[constant] = place;
  return rank;
}

/** The plan step for a kept step, with its lists as its operator states them. */
export function groundStep(problem: Problem, step: Step, schema: OperatorSchema): PlanStep {
  const operator = problem.operators[step.schema];
  const ground = (patterns: ReadonlyArray<Pattern>): GroundFact[] =>
    patterns.map((pattern) => {
      const args = instantiate(pattern, step.values).map((id) => problem.constants[id]);
      const fact = GroundFact.create(pattern.functorName, args);
      if (!fact.ok) throw new Error("Planner bug: the functor of a valid fact is invalid");
      return fact.value;
    });
  const cost = Cost.create(step.cost);
  if (!cost.ok) throw new Error("Planner bug: the value of a valid cost is invalid");
  const made = PlanStep.create({
    schemaName: schema.name,
    arguments: operator.parameters.map((slot) => problem.constants[step.values[slot]]),
    preconditions: ground(operator.needs),
    addList: ground(operator.adds),
    deleteList: ground(operator.deletes),
    cost: cost.value,
  });
  if (!made.ok) throw new Error("Planner bug: the name of a valid schema is invalid");
  return made.value;
}
