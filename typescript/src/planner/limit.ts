// What a model states about its own world, and the two tests of whether it is broken (planner design
// "Limits"; ADR-0017): one for a state, and one for conditions that must all hold in one state.

import { matchesUnordered, type State } from "../fact_store/state.ts";
import { compareCanonical, type Fact, factKeyOf, type GroundFact } from "../unification/fact.ts";
import { compareCodePoints } from "../unification/render.ts";
import { Substitution } from "../unification/substitution.ts";
import { isVariable, keyOf, type Term, type Variable } from "../unification/term.ts";
import type { PlanStep } from "./plan.ts";

// The largest count a limit can have, the largest signed 32-bit integer.
const MAX_COUNT = 2_147_483_647;

// The tests of whether a limit is broken, assigned in the class's static block.
let brokenInState: (limit: Limit, state: State) => ReadonlyArray<GroundFact> | undefined;
let brokenByConditions: (
  limit: Limit,
  conditions: ReadonlyArray<Fact>,
  theta: Substitution,
) => ReadonlyArray<Fact> | undefined;

/**
 * A statement that few facts of some shape can hold together, such as "a unit is in one place".
 *
 * It says that in every state the operators can reach from the start facts, for each value of the
 * `key`, at most `count` distinct facts match the `patterns`. With no key, all matching facts count
 * together.
 *
 * **The planner believes a limit and never checks it against the operators.** A true one lets it
 * answer an impossible goal at once, and drop work under `backward`. A false one can hide a plan,
 * though it can never make the planner return a plan that does not validate.
 *
 * This is authoring data: `SchemaSet.create` checks it.
 *
 * @example
 * ```ts
 * // An item is in one room or in the hand: limit 1 per ?item in(?item, ?room), holding(?item)
 * planner.Limit.of(1, [item], [inRoom, holding]);
 * ```
 */
export class Limit {
  /** The largest count a limit can have. */
  static readonly MAX_COUNT: number = MAX_COUNT;

  /** How many facts can hold together. */
  readonly count: number;
  /**
   * The variables whose values are counted apart, each once, in the order the first pattern uses
   * them.
   */
  readonly key: ReadonlyArray<Variable>;
  /** The facts that count. */
  readonly patterns: ReadonlyArray<Fact>;

  private constructor(count: number, key: ReadonlyArray<Variable>, patterns: ReadonlyArray<Fact>) {
    this.count = count;
    this.key = key;
    this.patterns = patterns;
    Object.freeze(this);
  }

  static {
    brokenInState = (limit: Limit, state: State): ReadonlyArray<GroundFact> | undefined =>
      limit.#brokenIn(state);
    brokenByConditions = (
      limit: Limit,
      conditions: ReadonlyArray<Fact>,
      theta: Substitution,
    ): ReadonlyArray<Fact> | undefined => limit.#brokenBy(conditions, theta);
  }

  /**
   * States that at most `count` facts match `patterns` for each value of the variables in `key`.
   * The key is a set: its order and any repeats are not kept. Copies both lists. It never fails:
   * `SchemaSet.create` judges the limit.
   */
  static of(count: number, key: Iterable<Variable>, patterns: Iterable<Fact>): Limit {
    const held = Object.freeze([...patterns]);
    const firstUse = (variable: Variable): number => {
      const at = held[0]?.args.findIndex((term) => isVariable(term) && term.equals(variable)) ?? -1;
      return at < 0 ? Number.MAX_SAFE_INTEGER : at;
    };
    // By first use in the first pattern, which every key variable of a valid limit is in. The name
    // orders the others, so that equality does not depend on the order they were given in.
    const sorted = [...key].sort(
      (a, b) =>
        firstUse(a) - firstUse(b) ||
        compareCodePoints(a.name, b.name) ||
        a.generation - b.generation,
    );
    const unique = sorted.filter((variable, i) => i === 0 || !variable.equals(sorted[i - 1]));
    return new Limit(count, Object.freeze(unique), held);
  }

  /** Structural equality: the count, the key as a set, and the patterns in order. */
  equals(other: Limit): boolean {
    return (
      this === other ||
      (Object.is(this.count, other.count) &&
        this.key.length === other.key.length &&
        this.key.every((variable, i) => variable.equals(other.key[i])) &&
        this.patterns.length === other.patterns.length &&
        this.patterns.every((pattern, i) => pattern.equals(other.patterns[i])))
    );
  }

  /**
   * The clause of the Planter language that states the limit, without its period:
   * `limit 1 per ?item in(?item, ?room), holding(?item)`. Like every display form, it does not
   * quote strings.
   */
  toString(): string {
    const key = this.key.length === 0 ? "" : ` per ${this.key.join(", ")}`;
    const patterns = this.patterns.length === 0 ? "" : ` ${this.patterns.join(", ")}`;
    return `limit ${this.count}${key}${patterns}`;
  }

  // The facts of `state` that break this limit, if any.
  #brokenIn(state: State): ReadonlyArray<GroundFact> | undefined {
    const matches: Array<{ fact: GroundFact; pattern: number; key: string }> = [];
    for (const [index, pattern] of this.patterns.entries()) {
      for (const found of matchesUnordered(state, pattern, Substitution.EMPTY)) {
        const key = groupKey(this.key.map((variable) => found.bindings.walk(variable)));
        matches.push({ fact: found.fact, pattern: index, key });
      }
    }
    if (matches.length <= this.count) return undefined;
    matches.sort((a, b) => compareCanonical(a.fact, b.fact) || a.pattern - b.pattern);

    const groups = new Map<string, GroundFact[]>();
    for (const { fact, key } of matches) {
      const group = groupOf(groups, key);
      // One fact's matches come together, so only the last can be this fact again.
      const last = group.at(-1);
      if (last !== undefined && factKeyOf(last) === factKeyOf(fact)) continue;
      group.push(fact);
      if (group.length > this.count) return Object.freeze(group);
    }
    return undefined;
  }

  // The conditions that break this limit under `theta`, if any, with the bindings applied.
  #brokenBy(conditions: ReadonlyArray<Fact>, theta: Substitution): ReadonlyArray<Fact> | undefined {
    const candidates = conditions
      .filter((condition) => this.patterns.some((pattern) => sameShape(pattern, condition)))
      .map((condition) => theta.applyFact(condition));
    if (candidates.length <= this.count) return undefined;
    candidates.sort(compareCanonical);

    const groups = new Map<string, Fact[]>();
    for (const condition of candidates) {
      for (const pattern of this.patterns) {
        const faced = this.#keyOfInstance(pattern, condition);
        if (faced === undefined) continue;
        const group = groupOf(groups, groupKey(faced));
        if (group.every((other) => certainlyDiffer(other, condition))) {
          group.push(condition);
          if (group.length > this.count) return Object.freeze(group);
        }
      }
    }
    return undefined;
  }

  // The terms of `condition` that face the key, when `condition` is an instance of `pattern`: when
  // every fact it can become matches the pattern.
  #keyOfInstance(pattern: Fact, condition: Fact): Term[] | undefined {
    if (!sameShape(pattern, condition)) return undefined;
    const faced = new Map<string, Term>();
    for (const [i, wanted] of pattern.args.entries()) {
      const term = condition.args[i];
      if (!isVariable(wanted)) {
        if (keyOf(wanted) !== keyOf(term)) return undefined;
        continue;
      }
      const earlier = faced.get(keyOf(wanted));
      if (earlier === undefined) faced.set(keyOf(wanted), term);
      else if (keyOf(earlier) !== keyOf(term)) return undefined;
    }
    const key: Term[] = [];
    for (const variable of this.key) {
      const term = faced.get(keyOf(variable));
      if (term === undefined) return undefined;
      key.push(term);
    }
    return key;
  }
}

/**
 * What a `limitBroken` failure names: a limit the model states, and the state that shows it to be
 * false.
 */
export class LimitBreach {
  /** The limit. When a state breaks several, it is the first in the order they were stated. */
  readonly limit: Limit;
  /** Facts of the state that the limit says cannot hold together, one more than its count. */
  readonly facts: ReadonlyArray<GroundFact>;
  /**
   * The index in the plan of the first step after which the limit is broken, counted from 0.
   * `undefined` when the start facts break it.
   */
  readonly stepIndex: number | undefined;
  /** The step at `stepIndex`. */
  readonly step: PlanStep | undefined;

  /** Builds the payload; `at` is absent when the start facts break the limit. Copies `facts`. */
  constructor(
    limit: Limit,
    facts: Iterable<GroundFact>,
    at?: { readonly index: number; readonly step: PlanStep },
  ) {
    this.limit = limit;
    this.facts = Object.freeze([...facts]);
    this.stepIndex = at?.index;
    this.step = at?.step;
    Object.freeze(this);
  }

  /** `'limit 1 holding(?item)' is broken by holding(cup), holding(plate) after step 2, ...`. */
  toString(): string {
    const where =
      this.stepIndex === undefined
        ? " in the start facts"
        : ` after step ${this.stepIndex + 1}, ${this.step}`;
    return `'${this.limit}' is broken by ${this.facts.join(", ")}${where}`;
  }
}

/**
 * The first of `limits` that the start facts break.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function startBreach(limits: ReadonlyArray<Limit>, state: State): LimitBreach | undefined {
  for (const limit of limits) {
    const facts = brokenInState(limit, state);
    if (facts !== undefined) return new LimitBreach(limit, facts);
  }
  return undefined;
}

/**
 * The first state after `initial` that breaks one of `limits` when `steps` are applied in order.
 * `initial` breaks none.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function planBreach(
  limits: ReadonlyArray<Limit>,
  initial: State,
  steps: ReadonlyArray<PlanStep>,
): LimitBreach | undefined {
  if (limits.length === 0) return undefined;
  let state = initial;
  for (const [index, step] of steps.entries()) {
    state = state.apply(step.deleteList, step.addList);
    for (const limit of limits) {
      // The state before kept the limit, so only an added fact can break it.
      const touched = step.addList.some((fact) =>
        limit.patterns.some((pattern) => sameShape(pattern, fact)),
      );
      if (!touched) continue;
      const facts = brokenInState(limit, state);
      if (facts !== undefined) return new LimitBreach(limit, facts, { index, step });
    }
  }
  return undefined;
}

/**
 * The first of `limits` that `conditions` break when they must all hold in one state, and the
 * conditions that show it, with the bindings of `theta` applied. It can miss a breach, and never
 * reports one that some binding would avoid.
 *
 * @internal Not re-exported from the package barrel; for use inside the library only.
 */
export function conditionsBreach(
  limits: ReadonlyArray<Limit>,
  conditions: ReadonlyArray<Fact>,
  theta: Substitution,
): { readonly limit: Limit; readonly conditions: ReadonlyArray<Fact> } | undefined {
  for (const limit of limits) {
    const breaking = brokenByConditions(limit, conditions, theta);
    if (breaking !== undefined) return { limit, conditions: breaking };
  }
  return undefined;
}

function groupKey(terms: ReadonlyArray<Term>): string {
  return JSON.stringify(terms.map(keyOf));
}

function groupOf<T>(groups: Map<string, T[]>, key: string): T[] {
  let group = groups.get(key);
  if (group === undefined) {
    group = [];
    groups.set(key, group);
  }
  return group;
}

function sameShape(a: Fact | GroundFact, b: Fact | GroundFact): boolean {
  return a.functor === b.functor && a.arity === b.arity;
}

// Whether no binding can make the two conditions one fact. Two conditions that only a shared
// variable keeps apart are not noticed.
function certainlyDiffer(a: Fact, b: Fact): boolean {
  return (
    !sameShape(a, b) ||
    a.args.some((x, i) => {
      const y = b.args[i];
      return !isVariable(x) && !isVariable(y) && keyOf(x) !== keyOf(y);
    })
  );
}
