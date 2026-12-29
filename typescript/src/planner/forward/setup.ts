// Setup (planner design "Forward Progression", "Setup"): lists the ground steps that can ever apply
// when deletes are ignored, drops those that cannot contribute to the goal, prices the rest, and
// hands the search a `Problem` in which every fact, step and object is a number. The matching of
// operators against facts is shared with `computing.ts`, which lists no steps first.

import type { State } from "../../fact_store/state.ts";
import { compareConstants, Fact, GroundFact } from "../../unification/fact.ts";
import { type Constant, isVariable, keyOf, type Variable } from "../../unification/term.ts";
import { checkCandidate, type CheckpointOptions } from "../checkpoint.ts";
import { Cost } from "../cost.ts";
import { comparisonsOf, type Goal } from "../goal.ts";
import {
  type Comparison,
  ComputedFact,
  type Effect,
  Expression,
  type ValueOf,
} from "../numbers.ts";
import { PlanStep } from "../plan.ts";
import { computes, type OperatorSchema, StepArguments } from "../schema.ts";
import { Alike } from "./alike.ts";
import type { Stop as ModelStop } from "./model.ts";

/** The number standing for a slot that has no value yet. No constant has it. */
export const UNBOUND = -1;

/** How setup ended when it did not end in a {@link Problem}. */
export interface SetupFailure {
  readonly kind: "cancelled" | "timeoutReached" | "groundStepLimitReached" | "searchExhausted";
  /** The number of ground steps held when it ended. */
  readonly groundSteps: number;
}

type Stop = ModelStop | undefined;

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

/** A fact that an operator adds. */
export interface Add {
  readonly functorName: string;
  readonly functor: number;
  readonly args: ReadonlyArray<Arg | Expression>;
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
  readonly comparisons: ReadonlyArray<Comparison>;
  readonly adds: ReadonlyArray<Add>;
  readonly deletes: ReadonlyArray<Pattern>;
  /** Whether a match can fail to be a step: it has a comparison or a sum. */
  readonly tested: boolean;
}

/** The constants that the operators and the goal name outside comparisons and sums. */
export function* namedConstants(
  operators: ReadonlyArray<Operator>,
  goal: ReadonlyArray<Pattern>,
): IterableIterator<number> {
  const lists = operators.flatMap(({ needs, adds, deletes }) => [needs, adds, deletes]);
  for (const list of [...lists, goal]) {
    for (const { args } of list) {
      for (const arg of args) if (typeof arg === "number" && !isSlot(arg)) yield arg;
    }
  }
}

function valueIn(
  slots: ReadonlyArray<Variable>,
  values: ReadonlyArray<number>,
  constants: ReadonlyArray<Constant>,
): ValueOf {
  return (variable: Variable): Constant | undefined =>
    constants[values[slots.findIndex((known) => known.equals(variable))]];
}

// Whether these values, one for each slot, make a step: every comparison is true and every sum
// gives a number.
function makesStep(
  operator: Operator,
  values: ReadonlyArray<number>,
  constants: ReadonlyArray<Constant>,
): boolean {
  const value = valueIn(operator.slots, values, constants);
  return (
    operator.comparisons.every((comparison) => comparison.holds(value)) &&
    operator.adds.every((add) =>
      add.args.every((arg) => typeof arg === "number" || arg.evaluate(value) !== undefined),
    )
  );
}

/** The goal, with its variables replaced by slots. */
export class GoalTest {
  readonly patterns: ReadonlyArray<Pattern>;
  readonly slots: ReadonlyArray<Variable>;
  readonly comparisons: ReadonlyArray<Comparison>;
  // For each condition, the comparisons whose variables all occur in it.
  readonly #own: ReadonlyArray<ReadonlyArray<Comparison>>;

  private constructor(
    patterns: ReadonlyArray<Pattern>,
    slots: ReadonlyArray<Variable>,
    comparisons: ReadonlyArray<Comparison>,
    own: ReadonlyArray<ReadonlyArray<Comparison>>,
  ) {
    this.patterns = patterns;
    this.slots = slots;
    this.comparisons = comparisons;
    this.#own = own;
  }

  static create(facts: Facts, goal: Goal): GoalTest {
    const slots: Variable[] = [];
    const patterns = goal.conditions.map((condition) => facts.pattern(condition, slots));
    const own = goal.conditions.map((condition) => comparisonsOf(goal, condition));
    return new GoalTest(patterns, slots, goal.comparisons, own);
  }

  /** Whether the fact meets the condition, taken on its own. */
  isMetBy(condition: number, fact: number, facts: Facts): boolean {
    const pattern = this.patterns[condition];
    if (pattern.functor !== facts.functorOf(fact)) return false;
    const values = new Array<number>(this.slots.length).fill(UNBOUND);
    if (!bind(pattern.args, facts.argsOf(fact), values, [])) return false;
    const own = this.#own[condition];
    if (own.length === 0) return true;
    const value = valueIn(this.slots, values, facts.constants);
    return own.every((comparison) => comparison.holds(value));
  }
}

/**
 * The constants and the facts met so far, numbered in the order they were met. A join matches only
 * the facts that were {@link Facts.publish published}.
 */
export class Facts {
  readonly constants: Constant[] = [];
  readonly #constantIds = new Map<string, number>();
  readonly #functorIds = new Map<string, number>();
  readonly #functorNames: string[] = [];
  readonly #functors: number[] = [];
  readonly #args: number[][] = [];
  readonly #ids = new Map<string, number>();
  readonly byFunctor: number[][] = [];
  readonly #byArgument = new Map<string, number[]>();
  /** The start facts are the first ones. */
  startCount = 0;

  /** The facts of the start state, none of them published. */
  static startingWith(initial: State): Facts {
    const facts = new Facts();
    for (const fact of initial.facts()) {
      const functor = facts.functor(fact.functor, fact.arity);
      facts.add(
        functor,
        fact.args.map((c) => facts.constant(c)),
      );
    }
    facts.startCount = facts.length;
    return facts;
  }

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
      this.#functorNames.push(name);
      this.byFunctor.push([]);
    }
    return id;
  }

  get functorCount(): number {
    return this.byFunctor.length;
  }

  /** The number of a fact, which is a new one when it was not met before. */
  add(functor: number, args: number[]): number {
    const key = `${functor}:${args.join(",")}`;
    const known = this.#ids.get(key);
    if (known !== undefined) return known;
    const id = this.#functors.length;
    this.#functors.push(functor);
    this.#args.push(args);
    this.#ids.set(key, id);
    return id;
  }

  /** Lets joins match the fact from now on. Each fact is published at most once. */
  publish(fact: number): void {
    const functor = this.#functors[fact];
    const args = this.#args[fact];
    this.byFunctor[functor].push(fact);
    for (let position = 0; position < args.length; position++) {
      const at = `${functor},${position},${args[position]}`;
      const list = this.#byArgument.get(at);
      if (list === undefined) this.#byArgument.set(at, [fact]);
      else list.push(fact);
    }
  }

  /** Adds the effect of a step, one whose sums give numbers. */
  addEffect(add: Add, operator: Operator, values: ReadonlyArray<number>): number {
    const args = add.args.map((arg) => {
      if (typeof arg === "number") return argValue(arg, values);
      const number = arg.evaluate(valueIn(operator.slots, values, this.constants));
      if (number === undefined) throw new Error("Planner bug: a step has a sum with no number");
      return this.constant(number);
    });
    return this.add(add.functor, args);
  }

  /** The fact as a host writes it. */
  spelled(fact: number): Fact {
    const made = Fact.create(
      this.#functorNames[this.#functors[fact]],
      this.#args[fact].map((id) => this.constants[id]),
    );
    if (!made.ok) throw new Error("Planner bug: the functor of a valid fact is invalid");
    return made.value;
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
    const deletes = patterns(schema.deleteList);
    const adds = schema.addList.map((effect) => this.#effect(effect, slots));
    const { comparisons } = schema;
    const tested = comparisons.length > 0 || computes(schema);
    return { slots, parameters, needs, comparisons, adds, deletes, tested };
  }

  #effect(effect: Effect, slots: Variable[]): Add {
    if (!(effect instanceof ComputedFact)) return this.pattern(effect, slots);
    const functor = this.functor(effect.functor, effect.arity);
    const args = effect.args.map((arg) => {
      if (arg instanceof Expression) return arg;
      return isVariable(arg) ? slotArg(slot(arg, slots)) : this.constant(arg);
    });
    return { functorName: effect.functor, functor, args };
  }

  /**
   * The fewest published facts that can match `pattern` under `values`, by one bound argument or
   * by none.
   */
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

/** The constants of a pattern's arguments under `values`. */
export const instantiate = (pattern: Pattern, values: ReadonlyArray<number>): number[] =>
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

/**
 * The ground steps found by joins, before any is dropped. The lists lie end to end: step `i` has
 * its values from `valuesAt[i]`, one for each slot of its operator, and so on.
 */
export class Found {
  readonly operator: number[] = [];
  readonly valuesAt: number[] = [];
  readonly values: number[] = [];
  readonly needsAt: number[] = [];
  readonly needs: number[] = [];
  // Filled by setup, which adds each step's effects.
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

/**
 * Finds the steps of one operator whose newest fact is `newest`, the fact published last, matched
 * by the precondition at `position`. Every other precondition is matched by a fact published
 * earlier, or by `newest` itself when it comes after `position`. So a match is found once, at the
 * first precondition that its newest fact matches, and no step is found twice.
 */
export class Join {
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

  /**
   * Finds the one step of an operator with no precondition. It has no variable either, since the
   * strategy refuses a parameter that no precondition binds.
   */
  runWithoutNeeds(): Stop {
    return checkCandidate(this.#guard.options, this.#guard.start) ?? this.#keep();
  }

  /** Finds the steps in which the precondition at `position` is the first that `newest` matches. */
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
      // The newest fact is the last of them.
      if (fact === undefined || (fact === this.#newest && frame.need < this.#position)) {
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
    if (best === undefined) return this.#keep();
    stack.push(best);
    return undefined;
  }

  #keep(): Stop {
    const found = this.#found;
    if (this.#operator.tested) {
      if (!makesStep(this.#operator, this.#values, this.#facts.constants)) return undefined;
    }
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
  const byFunctor = users(facts, operators, () => true);

  // An operator with no precondition is one step, which always applies.
  for (const [id, operator] of operators.entries()) {
    if (operator.needs.length > 0) continue;
    const stop = new Join(facts, operator, id, 0, 0, guard, found).runWithoutNeeds();
    if (stop !== undefined) return stop;
  }
  addEffects(facts, operators, found);

  for (let newest = 0; newest < facts.length; newest++) {
    facts.publish(newest);
    for (const [id, position] of byFunctor[facts.functorOf(newest)]) {
      const stop = new Join(facts, operators[id], id, newest, position, guard, found).run();
      if (stop !== undefined) return stop;
    }
    addEffects(facts, operators, found);
  }
  return undefined;
}

/** For each functor, the preconditions its facts can match: an operator and a position. */
export type Users = ReadonlyArray<ReadonlyArray<readonly [operator: number, position: number]>>;

/** The preconditions of the operators that `isKept` accepts, by functor. */
export function users(
  facts: Facts,
  operators: ReadonlyArray<Operator>,
  isKept: (operator: number) => boolean,
): Users {
  const byFunctor: Array<Array<readonly [number, number]>> = facts.byFunctor.map(() => []);
  for (const [id, operator] of operators.entries()) {
    if (!isKept(id)) continue;
    for (const [position, need] of operator.needs.entries()) {
      byFunctor[need.functor].push([id, position]);
    }
  }
  return byFunctor;
}

// Adds the effects of the steps found since the last call to the facts reached.
function addEffects(facts: Facts, operators: ReadonlyArray<Operator>, found: Found): void {
  for (let step = found.addsAt.length; step < found.length; step++) {
    const values = found.valuesOf(step);
    const operator = operators[found.operator[step]];
    found.addsAt.push(found.adds.length);
    for (const add of operator.adds) found.adds.push(facts.addEffect(add, operator, values));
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

/** One goal condition, with every reached fact that meets it on its own and can hold. */
export interface Condition {
  /** A fact is `-1` when it is known to hold. */
  readonly matches: ReadonlyArray<{ readonly fact: number; readonly args: ReadonlyArray<number> }>;
  /** Whether a fixed fact meets it, so that it is met in every state. */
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
  readonly goal: GoalTest;
  readonly conditions: ReadonlyArray<Condition>;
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
 * facts `holds` marks, and every comparison true. `conditions` lists the facts to try.
 * Conditions that share variables can take exponentially many tries, so each one is a
 * checkpoint. It backtracks on an explicit stack, so a goal may have any length.
 */
export function isSatisfied(
  goal: GoalTest,
  constants: ReadonlyArray<Constant>,
  conditions: ReadonlyArray<Condition>,
  holds: Uint8Array,
  { options, start }: Guard,
): boolean | "cancelled" | "timeoutReached" {
  const values = new Array<number>(goal.slots.length).fill(UNBOUND);
  const trail: number[] = [];
  // `next[i]` is the next match to try for condition `i`, and `depth[i]` the trail before it.
  const next = [0];
  const depth = [0];
  while (next.length > 0) {
    const position = next.length - 1;
    if (position === conditions.length) {
      const value = valueIn(goal.slots, values, constants);
      if (goal.comparisons.every((comparison) => comparison.holds(value))) return true;
      next.pop();
      depth.pop();
      continue;
    }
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
    if (!bind(goal.patterns[position].args, found.args, values, trail)) continue;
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
  const facts = Facts.startingWith(initial);
  const operators = schemas.map((schema) => facts.operator(schema));
  const test = GoalTest.create(facts, goal);

  const found = new Found(operators);
  const reached = reach(facts, operators, found, guard);
  const groundSteps = found.length;
  const failed = (kind: SetupFailure["kind"]): { failure: SetupFailure } => ({
    failure: { kind, groundSteps },
  });
  if (reached !== undefined) return failed(reached);

  // Step 3: each condition on its own must be met by a reached fact.
  const goalMatches: number[][] = [];
  for (const [condition, pattern] of test.patterns.entries()) {
    const matching = facts.byFunctor[pattern.functor].filter((fact) =>
      test.isMetBy(condition, fact, facts),
    );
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
    // A cost function can tell two objects apart in a way that no fact shows.
    const priced = steps
      .filter((step) => schemas[step.schema].cost.kind === "computed")
      .flatMap((step) => operators[step.schema].parameters.map((slot) => step.values[slot]));
    const numeric = comparesOrComputes(schemas, goal);
    const detected = Alike.detect(facts, operators, test.patterns, priced, numeric, guard);
    if (typeof detected === "string") return failed(detected);
    alike = detected;
    for (const step of steps) step.member = alike.memberOf(step.values);
  }
  for (const fact of changeableFacts) alike.list(facts.functorOf(fact), facts.argsOf(fact));

  const conditions: Condition[] = goalMatches.map((matching) => {
    const matches = matching
      // A fixed fact that is not a start fact holds in no state.
      .filter((fact) => number[fact] !== UNBOUND || fact < facts.startCount)
      .map((fact) => ({ fact: number[fact], args: facts.argsOf(fact) }));
    return { matches, always: matches.some((m) => m.fact === UNBOUND) };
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
      goal: test,
      conditions,
      conditionsOf,
      neededBy,
      alike,
      groundSteps,
      constants: facts.constants,
      operators,
    },
  };
}

/** Whether an operator or the goal compares or computes numbers, so that two numbers differ. */
export function comparesOrComputes(schemas: ReadonlyArray<OperatorSchema>, goal: Goal): boolean {
  return (
    goal.comparisons.length > 0 ||
    schemas.some((schema) => schema.comparisons.length > 0 || computes(schema))
  );
}

/** Works out the cost of one step. */
export function price(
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
export function groundStep(
  operator: Operator,
  constants: ReadonlyArray<Constant>,
  step: Step,
  schema: OperatorSchema,
): PlanStep {
  const value = valueIn(operator.slots, step.values, constants);
  const constantOf = (arg: Arg | Expression): Constant => {
    if (typeof arg === "number") return constants[argValue(arg, step.values)];
    const number = arg.evaluate(value);
    if (number === undefined) throw new Error("Planner bug: a step has a sum with no number");
    return number;
  };
  const ground = (patterns: ReadonlyArray<Add>): GroundFact[] =>
    patterns.map((pattern) => {
      const fact = GroundFact.create(pattern.functorName, pattern.args.map(constantOf));
      if (!fact.ok) throw new Error("Planner bug: the functor of a valid fact is invalid");
      return fact.value;
    });
  const cost = Cost.create(step.cost);
  if (!cost.ok) throw new Error("Planner bug: the value of a valid cost is invalid");
  const made = PlanStep.create({
    schemaName: schema.name,
    arguments: operator.parameters.map((slot) => constants[step.values[slot]]),
    preconditions: ground(operator.needs),
    addList: ground(operator.adds),
    deleteList: ground(operator.deletes),
    cost: cost.value,
  });
  if (!made.ok) throw new Error("Planner bug: the name of a valid schema is invalid");
  return made.value;
}
