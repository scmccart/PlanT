/**
 * The oracle: a uniform-cost search forward from a world's start state over every reachable
 * ground state, recording the least cost to reach each (openspec change `solve-rate-yardstick`,
 * design decision 4).
 *
 * It is a test oracle for tiny worlds, not a planner. It matches preconditions against fact-store
 * states and applies effects to them, and it never calls the planner: this module uses the
 * unification and fact store layers only, and takes its operators as plain values.
 *
 * @module
 */

import { type factStore, unification } from "../../../typescript/src/mod.ts";
import type { Answer } from "./answer.ts";
import { holds, sumUnder } from "./arithmetic.ts";
import type { WorldFault } from "./violation.ts";
import {
  type Addition,
  MAX_REACHABLE_STATES,
  type Operator,
  type StatedLimit,
  type World,
} from "./world.ts";

/** What the search found: how many states it reached, and one answer for each goal asked. */
export interface Judgement {
  /** The number of distinct ground states reachable from the start state, the start included. */
  readonly reachableStates: number;
  /** One answer for each goal, in the order the goals were given. */
  readonly answers: readonly Answer[];
}

/** One state a single step reaches, with the operator of that step. */
export interface Successor {
  /** The operator whose step was applied. */
  readonly operator: Operator;
  /** The state after the step: `(state - deletes) + adds`. */
  readonly state: factStore.State;
}

/**
 * Every binding that makes each of `conditions`, from position `from` on, a fact of `state`. The
 * substitution is threaded from one condition to the next, so a variable two conditions share is
 * bound once.
 */
function* bindings(
  state: factStore.State,
  conditions: readonly unification.Fact[],
  from: number,
  theta: unification.Substitution,
): Generator<unification.Substitution> {
  if (from === conditions.length) {
    yield theta;
    return;
  }
  for (const match of state.matches(conditions[from], theta)) {
    yield* bindings(state, conditions, from + 1, match.bindings);
  }
}

/**
 * Whether `state` satisfies the goal `conditions`: some one binding makes every condition a fact
 * of the state. `log(?b)` holds in a state with a `log` fact for any constant. The empty goal
 * holds in every state.
 */
export function satisfies(
  state: factStore.State,
  conditions: readonly unification.Fact[],
): boolean {
  return bindings(state, conditions, 0, unification.Substitution.EMPTY).next().done !== true;
}

function ground(
  facts: readonly unification.Fact[],
  theta: unification.Substitution,
): unification.GroundFact[] {
  return facts.map((fact) => {
    const grounded = theta.applyFact(fact).toGround();
    if (grounded === undefined) {
      // A World's parameters are all in preconditions, and the language rejects an effect
      // variable that is in neither, so matching the preconditions binds every effect variable.
      throw new Error(`solve-rate bug: effect ${fact} is not ground after its preconditions match`);
    }
    return grounded;
  });
}

/** The facts that `additions` give under `theta`, or `undefined` when some sum gives no number. */
function added(
  additions: readonly Addition[],
  theta: unification.Substitution,
): unification.GroundFact[] | undefined {
  const facts: unification.Fact[] = [];
  for (const { functor, args } of additions) {
    const terms: unification.Term[] = [];
    for (const arg of args) {
      const term = "rest" in arg ? sumUnder(arg, theta) : arg;
      if (term === undefined) return undefined;
      terms.push(term);
    }
    const fact = unification.Fact.create(functor, terms);
    if (!fact.ok) throw new Error(`solve-rate bug: ${functor} is not a fact's functor`);
    facts.push(fact.value);
  }
  return ground(facts, theta);
}

/**
 * Every ground step that applies in `state`, as the state it leads to: one for each operator and
 * each binding of its preconditions under which its comparisons are true and its sums all give a
 * number. A step that changes nothing, and two steps that reach the same state, are all given; the
 * search tells states apart.
 */
export function* successors(
  state: factStore.State,
  operators: readonly Operator[],
): Generator<Successor> {
  for (const operator of operators) {
    for (const theta of bindings(
      state,
      operator.preconditions,
      0,
      unification.Substitution.EMPTY,
    )) {
      if (!operator.comparisons.every((comparison) => holds(comparison, theta))) continue;
      const adds = added(operator.adds, theta);
      if (adds === undefined) continue;
      yield { operator, state: state.apply(ground(operator.deletes, theta), adds) };
    }
  }
}

function signatureOf(fact: { functor: string; args: readonly unknown[] }): string {
  return JSON.stringify([fact.functor, fact.args.length]);
}

/** A text equal for two facts exactly when they are one fact: it tells `"1"` from the integer `1`. */
function textOf(fact: unification.GroundFact): string {
  return JSON.stringify([fact.functor, ...fact.args.map((arg) => [arg.kind, String(arg.value)])]);
}

/**
 * The fault of `state` when it breaks one of `limits`: when, for some value of a limit's key, more
 * distinct facts than its count match its patterns. A fact two patterns match counts once.
 *
 * The counting is the oracle's own, and not the planner's test of the same thing, so that a mistake
 * in that test cannot also hide here.
 */
function brokenLimit(
  state: factStore.State,
  limits: readonly StatedLimit[],
): WorldFault | undefined {
  for (const limit of limits) {
    const groups = new Map<string, Map<string, unification.GroundFact>>();
    for (const pattern of limit.patterns) {
      for (const match of state.matches(pattern, unification.Substitution.EMPTY)) {
        const key = JSON.stringify(
          limit.key.map((variable) => {
            const value = match.bindings.walk(variable);
            if (unification.isVariable(value)) {
              // The schema set rejects a limit with a key variable that some pattern lacks.
              throw new Error(`solve-rate bug: key ${variable} of '${limit.text}' is not bound`);
            }
            return [value.kind, String(value.value)];
          }),
        );
        const group = groups.get(key) ?? new Map<string, unification.GroundFact>();
        groups.set(key, group.set(textOf(match.fact), match.fact));
      }
    }
    for (const group of groups.values()) {
      if (group.size <= limit.count) continue;
      return {
        rule: "limitBrokenInState",
        limit: limit.text,
        facts: [...group.values()].map(String).sort(),
        state: [...state.facts()].map(String).sort(),
      };
    }
  }
  return undefined;
}

/** A fact that no operator can add or delete, so every reachable state holds it or none does. */
const FIXED = -1;

/**
 * Builds the function that gives a state its key: a string equal for two states reachable in
 * this world exactly when they hold the same facts.
 *
 * Only a fact whose functor and arity some operator adds or deletes can differ between two
 * reachable states; every other fact of the start state is in all of them. The key therefore
 * lists only the facts that can change, which keeps it short in a world with many fixed facts.
 * Each distinct fact gets a number the first time it is seen, by a text that tells the string
 * `"1"` from the integer `1`, and the key is those numbers in order.
 */
function stateKeys(operators: readonly Operator[]): (state: factStore.State) => string {
  const changeable = new Set(
    operators.flatMap((operator) => [...operator.adds, ...operator.deletes].map(signatureOf)),
  );
  const numbers = new Map<string, number>();
  const known = new WeakMap<unification.GroundFact, number>();

  const numberOf = (fact: unification.GroundFact): number => {
    let found = known.get(fact);
    if (found === undefined) {
      if (changeable.has(signatureOf(fact))) {
        const text = textOf(fact);
        found = numbers.get(text) ?? numbers.size;
        numbers.set(text, found);
      } else {
        found = FIXED;
      }
      known.set(fact, found);
    }
    return found;
  };

  return (state: factStore.State): string => {
    const present: number[] = [];
    for (const fact of state.facts()) {
      const found = numberOf(fact);
      if (found !== FIXED) present.push(found);
    }
    return present.sort((a, b) => a - b).join(",");
  };
}

/** A state waiting to be expanded, at the cost of the path that queued it. */
interface Queued {
  readonly cost: number;
  readonly key: string;
  readonly state: factStore.State;
}

/** Adds `entry` to the binary min-heap `heap`, ordered by cost. */
function push(heap: Queued[], entry: Queued): void {
  let child = heap.length;
  heap.push(entry);
  while (child > 0) {
    const parent = (child - 1) >> 1;
    if (heap[parent].cost <= entry.cost) break;
    heap[child] = heap[parent];
    child = parent;
  }
  heap[child] = entry;
}

/** Removes and returns the cheapest entry of `heap`, or `undefined` when it is empty. */
function pop(heap: Queued[]): Queued | undefined {
  const top = heap[0];
  const last = heap.pop();
  if (top === undefined || last === undefined || heap.length === 0) return top;
  let parent = 0;
  for (;;) {
    let child = 2 * parent + 1;
    if (child >= heap.length) break;
    if (child + 1 < heap.length && heap[child + 1].cost < heap[child].cost) child += 1;
    if (heap[child].cost >= last.cost) break;
    heap[parent] = heap[child];
    parent = child;
  }
  heap[parent] = last;
  return top;
}

/**
 * Searches every state reachable from the start of `world` and answers each of `goals`, a goal
 * being a list of conditions that may hold variables.
 *
 * - A goal the start state satisfies holds at the start.
 * - Any other goal that some reachable state satisfies is solvable, at the least cost of reaching
 *   such a state. States are expanded in order of cost, so the first one to satisfy a goal gives
 *   its least cost, and a state first reached by a dear path is expanded at the cost of the
 *   cheapest.
 * - A goal no reachable state satisfies is impossible.
 *
 * Fails with world rule 3 when the world has more than `limit` reachable states, and then gives
 * no answer at all. `limit` is at most {@link MAX_REACHABLE_STATES}.
 *
 * Fails with world rule 4 in the same way when a state it reaches, the start included, breaks a
 * limit the world states. A limit has no other part in the search: it never answers a goal.
 */
export function judge(
  world: World,
  goals: readonly (readonly unification.Fact[])[],
  limit: number = MAX_REACHABLE_STATES,
): unification.Result<Judgement, WorldFault> {
  const bound = Math.min(limit, MAX_REACHABLE_STATES);
  const keyOf = stateKeys(world.operators);

  const brokenAtStart = brokenLimit(world.start, world.limits);
  if (brokenAtStart !== undefined) return unification.err(brokenAtStart);

  // A goal can hold in a state only if each of its conditions does on its own, so each distinct
  // condition is matched once per state and a goal is matched whole only when all of its own pass.
  const distinct: unification.Fact[] = [];
  const parts = goals.map((conditions) =>
    conditions.map((condition) => {
      const known = distinct.findIndex((other) => other.equals(condition));
      return known >= 0 ? known : distinct.push(condition) - 1;
    }),
  );

  const answers: (Answer | undefined)[] = goals.map((conditions) =>
    satisfies(world.start, conditions) ? { answer: "holdsAtStart" } : undefined,
  );
  let unanswered = answers.filter((answer) => answer === undefined).length;

  const startKey = keyOf(world.start);
  const least = new Map<string, number>([[startKey, 0]]);
  const frontier: Queued[] = [];
  push(frontier, { cost: 0, key: startKey, state: world.start });

  for (let entry = pop(frontier); entry !== undefined; entry = pop(frontier)) {
    // A cheaper path to this state was found after this entry was queued.
    if (entry.cost !== least.get(entry.key)) continue;
    const { cost, state } = entry;

    if (unanswered > 0) {
      const satisfied = distinct.map((condition) => satisfies(state, [condition]));
      goals.forEach((conditions, goal) => {
        if (answers[goal] !== undefined) return;
        if (!parts[goal].every((part) => satisfied[part])) return;
        if (conditions.length > 1 && !satisfies(state, conditions)) return;
        answers[goal] = { answer: "solvable", leastCost: cost };
        unanswered -= 1;
      });
    }

    for (const next of successors(state, world.operators)) {
      const reached = cost + next.operator.cost;
      const key = keyOf(next.state);
      const known = least.get(key);
      if (known !== undefined && known <= reached) continue;
      if (known === undefined) {
        if (least.size >= bound) {
          return unification.err({ rule: "tooManyReachableStates", limit: bound });
        }
        const broken = brokenLimit(next.state, world.limits);
        if (broken !== undefined) return unification.err(broken);
      }
      least.set(key, reached);
      push(frontier, { cost: reached, key, state: next.state });
    }
  }

  return unification.ok({
    reachableStates: least.size,
    answers: answers.map((answer) => answer ?? { answer: "impossible" }),
  });
}
